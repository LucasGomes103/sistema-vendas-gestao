using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SistemaVendas.Api.Comum;
using SistemaVendas.Application.Comum;
using SistemaVendas.Domain.Catalogo;
using SistemaVendas.Domain.Estoque;
using SistemaVendas.Domain.Lojas;
using SistemaVendas.Infrastructure.Assinaturas;
using SistemaVendas.Infrastructure.Dados;
using SistemaVendas.Infrastructure.Seguranca;
using SistemaVendas.Infrastructure.WhatsApp;

namespace SistemaVendas.Api.Endpoints;

/// <summary>Checklist do assistente de configuração. Concluido = o dono terminou ou dispensou o passo a passo.</summary>
public record AssistenteSaida(bool Concluido, bool ProntaParaVender, int Resolvidos, int Total, IReadOnlyList<PassoAssistente> Passos);

public record PularPassoEntrada(bool Pular);

/// <summary>Produtos de uma vez: lista do formulário ou texto colado da planilha (nome, preço, quantidade).</summary>
public record ProdutosRapidosEntrada(List<ProdutoRapido>? Itens, string? Planilha);

public record ProdutosRapidosSaida(int Criados, int ComEstoque, IReadOnlyList<ErroDeLinha> Erros);

/// <summary>Dados básicos da loja que o dono edita (no assistente e em Configuração). Horários em "HH:mm".</summary>
public record DadosLojaDto(string? Nome, string? Segmento, string? HorarioInicio, string? HorarioFim, string? Slug = null);

/// <summary>
/// Assistente de configuração (fase 5 do SaaS): a loja nova sai do cadastro e o dono segue um passo a passo até
/// estar pronta para vender. Os passos se marcam sozinhos pelo que existe na loja; "loja" e "robo" o dono confirma.
/// </summary>
public static class AssistenteEndpoints
{
    public static void MapAssistenteEndpoints(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/config/assistente").WithTags("Assistente").RequireAuthorization(AuthEndpoints.PoliticaDono);

        grupo.MapGet("/", async (AppDbContext db, ILojaAtual loja, ServicoAssistente servico, CancellationToken ct) =>
            await servico.SaidaAsync(await db.Lojas.AsNoTracking().FirstAsync(l => l.Id == loja.LojaId, ct), ct));

        // Dá como feito um passo que só o dono pode confirmar (ex.: revisou as mensagens do robô).
        grupo.MapPost("/{passo}/confirmar", async (string passo, AppDbContext db, ILojaAtual loja, ServicoAssistente servico, CancellationToken ct) =>
        {
            if (!RegrasAssistente.Confirmaveis.Contains(passo))
                return Results.Problem("Este passo se marca sozinho quando a configuração fica pronta.", statusCode: StatusCodes.Status422UnprocessableEntity);
            var l = await db.Lojas.FirstAsync(x => x.Id == loja.LojaId, ct);
            l.AssistenteConfirmados = RegrasAssistente.Alternar(l.AssistenteConfirmados, passo, true);
            l.AssistentePulados = RegrasAssistente.Alternar(l.AssistentePulados, passo, false);
            await db.SaveChangesAsync(ct);
            return Results.Ok(await servico.SaidaAsync(l, ct));
        });

        // Deixa um passo para depois (ou volta a mostrar como pendente).
        grupo.MapPost("/{passo}/pular", async (string passo, PularPassoEntrada e, AppDbContext db, ILojaAtual loja, ServicoAssistente servico, CancellationToken ct) =>
        {
            if (!RegrasAssistente.Existe(passo))
                return Results.Problem("Passo desconhecido.", statusCode: StatusCodes.Status404NotFound);
            var l = await db.Lojas.FirstAsync(x => x.Id == loja.LojaId, ct);
            l.AssistentePulados = RegrasAssistente.Alternar(l.AssistentePulados, passo, e.Pular);
            await db.SaveChangesAsync(ct);
            return Results.Ok(await servico.SaidaAsync(l, ct));
        });

        // Fecha o passo a passo (o painel deixa de abrir o assistente sozinho; o checklist segue em Configuração).
        grupo.MapPost("/concluir", async (AppDbContext db, ILojaAtual loja, ServicoAssistente servico, CancellationToken ct) =>
        {
            var l = await db.Lojas.FirstAsync(x => x.Id == loja.LojaId, ct);
            l.AssistenteConcluidoEm ??= DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.Ok(await servico.SaidaAsync(l, ct));
        });

        grupo.MapPost("/reabrir", async (AppDbContext db, ILojaAtual loja, ServicoAssistente servico, CancellationToken ct) =>
        {
            var l = await db.Lojas.FirstAsync(x => x.Id == loja.LojaId, ct);
            l.AssistenteConcluidoEm = null;
            await db.SaveChangesAsync(ct);
            return Results.Ok(await servico.SaidaAsync(l, ct));
        });

        // Cadastro rápido: cria os produtos e dá a entrada do estoque inicial já liberado, num local de venda padrão.
        // Nada é salvo se alguma linha tiver erro (o dono corrige e manda de novo). Nome repetido só soma estoque.
        grupo.MapPost("/produtos", async (ProdutosRapidosEntrada e, AppDbContext db, ILojaAtual loja, ServicoLimites limites,
            ClaimsPrincipal user, CancellationToken ct) =>
        {
            var lojaId = loja.LojaId!.Value;
            List<ProdutoRapido> itens;
            List<ErroDeLinha> erros;
            if (!string.IsNullOrWhiteSpace(e.Planilha))
                (itens, erros) = RegrasImportacao.Ler(e.Planilha);
            else
            {
                itens = (e.Itens ?? []).Take(RegrasImportacao.MaximoDeLinhas + 1).ToList();
                erros = itens.Select((p, i) => RegrasImportacao.Validar(p.Nome, p.Preco, p.Quantidade) is { } erro ? new ErroDeLinha(i + 1, erro) : null)
                    .OfType<ErroDeLinha>().ToList();
                if (itens.Count > RegrasImportacao.MaximoDeLinhas)
                    erros.Insert(0, new ErroDeLinha(0, $"Mande no máximo {RegrasImportacao.MaximoDeLinhas} produtos de cada vez."));
            }
            if (itens.Count == 0 && erros.Count == 0)
                erros.Add(new ErroDeLinha(0, "Nenhum produto informado."));
            if (erros.Count > 0)
                return Results.UnprocessableEntity(new ProdutosRapidosSaida(0, 0, erros));

            var existentes = (await db.Especies.Where(x => x.Ativo).ToListAsync(ct))
                .GroupBy(x => x.NomePopular.Trim().ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());
            var novos = itens.Select(p => p.Nome.Trim().ToLowerInvariant()).Distinct().Count(n => !existentes.ContainsKey(n));
            if (novos > 0 && await limites.ErroMaisProdutosAsync(lojaId, novos, ct) is { } passou)
                return Results.UnprocessableEntity(new ProdutosRapidosSaida(0, 0, [new ErroDeLinha(0, passou)]));

            var segmento = await db.Lojas.Where(l => l.Id == lojaId).Select(l => l.Segmento).FirstAsync(ct);
            var local = await db.Tanques.Where(t => t.Ativo && t.Tipo == TipoTanque.Venda).OrderBy(t => t.Nome).FirstOrDefaultAsync(ct);
            if (local is null)
            {
                local = new Tanque { LojaId = lojaId, Nome = Vocabulario.Para(segmento).Aquario ? "Tanque de venda" : "Estoque da loja", Tipo = TipoTanque.Venda };
                db.Tanques.Add(local);
            }

            var usuarioId = Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var u) ? u : (Guid?)null;
            int criados = 0, comEstoque = 0;
            foreach (var p in itens)
            {
                var chave = p.Nome.Trim().ToLowerInvariant();
                if (!existentes.TryGetValue(chave, out var especie))
                {
                    especie = new Especie { LojaId = lojaId, NomePopular = p.Nome.Trim(), Preco = p.Preco };
                    db.Especies.Add(especie);
                    existentes[chave] = especie;
                    criados++;
                }
                if (p.Quantidade > 0)
                {
                    var (lote, mov) = RegrasEstoque.Receber(lojaId, especie.Id, local, null, p.Quantidade, null, 0, DateTimeOffset.UtcNow);
                    mov.UsuarioId = usuarioId;
                    db.Lotes.Add(lote);
                    db.Movimentos.Add(mov);
                    comEstoque++;
                }
            }
            await db.SaveChangesAsync(ct);
            return Results.Ok(new ProdutosRapidosSaida(criados, comEstoque, []));
        });

        var dados = app.MapGroup("/config/loja").WithTags("Assistente").RequireAuthorization(AuthEndpoints.PoliticaDono);

        dados.MapGet("/", async (AppDbContext db, ILojaAtual loja, CancellationToken ct) =>
        {
            var l = await db.Lojas.AsNoTracking().FirstAsync(x => x.Id == loja.LojaId, ct);
            return Dto(l);
        });

        // Salvar os dados também confirma o passo "loja" do assistente. O nome novo vale no menu na hora (sessão renovada).
        dados.MapPut("/", async (DadosLojaDto e, AppDbContext db, ILojaAtual loja, HttpContext http, CancellationToken ct) =>
        {
            var nome = e.Nome?.Trim() ?? "";
            var segmento = e.Segmento?.Trim() ?? "";
            if (nome.Length is < 2 or > 120)
                return Erro("Informe o nome da loja.");
            if (segmento.Length is < 2 or > 60)
                return Erro("Informe o tipo de loja (ex.: roupas, pet shop, aquarismo).");
            if (!TimeOnly.TryParse(e.HorarioInicio, out var inicio) || !TimeOnly.TryParse(e.HorarioFim, out var fim))
                return Erro("Informe o horário de atendimento (ex.: 09:00 às 18:00).");
            if (fim <= inicio)
                return Erro("O fim do atendimento precisa ser depois do início.");

            var l = await db.Lojas.FirstAsync(x => x.Id == loja.LojaId, ct);
            var mudouNome = l.Nome != nome;
            l.Nome = nome;
            l.Segmento = segmento;
            l.HorarioInicio = new TimeOnly(inicio.Hour, inicio.Minute);
            l.HorarioFim = new TimeOnly(fim.Hour, fim.Minute);
            l.AssistenteConfirmados = RegrasAssistente.Alternar(l.AssistenteConfirmados, RegrasAssistente.Loja, true);
            l.AssistentePulados = RegrasAssistente.Alternar(l.AssistentePulados, RegrasAssistente.Loja, false);
            await db.SaveChangesAsync(ct);

            if (mudouNome && http.User.FindFirstValue(Sessao.ClaimSuporteOrigem) is null)
            {
                var id = Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
                if (await db.Usuarios.FirstOrDefaultAsync(u => u.Id == id, ct) is { } usuario)
                    await Sessao.EntrarAsync(http, usuario, l);
            }
            return Results.Ok(Dto(l));
        });
    }

    private static DadosLojaDto Dto(Loja l) =>
        new(l.Nome, l.Segmento, l.HorarioInicio.ToString("HH:mm"), l.HorarioFim.ToString("HH:mm"), l.Slug);

    private static IResult Erro(string mensagem) => Results.Problem(mensagem, statusCode: StatusCodes.Status422UnprocessableEntity);
}

/// <summary>Lê no banco o que a loja já tem para montar o checklist.</summary>
public class ServicoAssistente(AppDbContext db, CredenciaisDaLoja credenciais, ServicoLimites limites, IOptions<WhatsAppOptions> wa)
{
    public async Task<AssistenteSaida> SaidaAsync(Loja loja, CancellationToken ct)
    {
        var passos = RegrasAssistente.Passos(loja, await SituacaoAsync(loja, ct));
        var (resolvidos, total) = RegrasAssistente.Contagem(passos);
        return new AssistenteSaida(loja.AssistenteConcluidoEm is not null, RegrasAssistente.ProntaParaVender(passos), resolvidos, total, passos);
    }

    private async Task<SituacaoDaLoja> SituacaoAsync(Loja loja, CancellationToken ct)
    {
        var temProduto = Saldos.DisponivelPorEspecie(await Saldos.PorLoteAsync(db, ct)).Values.Any(v => v > 0);
        // A loja da ponte por QR (só a loja original) conta como conectada; as outras precisam da conta oficial.
        var whatsApp = wa.Value.ProvedorDa(loja.Slug) == "Local" || await credenciais.WhatsAppAsync(loja.Id, ct) is not null;
        var cartao = await credenciais.MercadoPagoAsync(loja.Id, ct) is not null;
        var frete = await db.FretesPorKm.AsNoTracking().AnyAsync(f => f.Ativo && f.CepOrigem > 0, ct);
        var entregas = await limites.TemRecursoAsync(loja.Id, RecursoDoPlano.Entregas, ct);
        var simulou = await db.Conversas.AsNoTracking().AnyAsync(c => c.Simulada, ct);
        return new SituacaoDaLoja(temProduto, whatsApp, ServicoPedidos.PixPronto(loja), cartao, frete, entregas, simulou);
    }
}
