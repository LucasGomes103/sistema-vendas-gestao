using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SistemaVendas.Api.Comum;
using SistemaVendas.Application.Comum;
using SistemaVendas.Domain.Lojas;
using SistemaVendas.Infrastructure.Assinaturas;
using SistemaVendas.Infrastructure.Dados;
using SistemaVendas.Infrastructure.Seguranca;
using SistemaVendas.Infrastructure.WhatsApp;

namespace SistemaVendas.Api.Endpoints;

/// <summary>Checklist do assistente de configuração. Concluido = o dono terminou ou dispensou o passo a passo.</summary>
public record AssistenteSaida(bool Concluido, bool ProntaParaVender, int Resolvidos, int Total, IReadOnlyList<PassoAssistente> Passos);

public record PularPassoEntrada(bool Pular);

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
