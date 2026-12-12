using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SistemaVendas.Domain.Lojas;
using SistemaVendas.Domain.Vendas;
using SistemaVendas.Infrastructure.Assinaturas;
using SistemaVendas.Infrastructure.Dados;
using SistemaVendas.Infrastructure.IA;
using SistemaVendas.Infrastructure.Seguranca;

namespace SistemaVendas.Api.Endpoints;

public record LojaAdminSaida(
    Guid Id, string Nome, string Slug, string? Segmento, string Status, string? MotivoSuspensao, DateTimeOffset CriadoEm,
    string? Dono, string? EmailDono, bool EmailConfirmado, int Usuarios, int Produtos,
    int Conversas30Dias, int Pedidos30Dias, decimal Vendido30Dias, DateTimeOffset? UltimaMensagemEm,
    bool WhatsAppProprio, bool MercadoPagoProprio, bool LojaOriginal)
{
    /// <summary>Último acesso ao painel de qualquer usuário da loja.</summary>
    public DateTimeOffset? UltimoAcessoEm { get; init; }
    public int RespostasRobo30Dias { get; init; }
    public long TokensIa30Dias { get; init; }
    public int FalhasIa30Dias { get; init; }

    /// <summary>Respostas com IA neste mês e o limite que vale para a loja (0 = sem limite).</summary>
    public int RespostasIaMes { get; init; }
    public int LimiteIaMes { get; init; }

    /// <summary>Limite próprio da loja; null = padrão da plataforma (IA__LimiteRespostasMes).</summary>
    public int? LimiteIaProprio { get; init; }

    /// <summary>Assinatura: plano (null = isenta), situação de hoje, status combinado e até quando vale.</summary>
    public string? Plano { get; init; }
    public string SituacaoAssinatura { get; init; } = "Isenta";
    public string StatusAssinatura { get; init; } = "Isenta";
    public DateTimeOffset? VenceEm { get; init; }
    public string? MpStatus { get; init; }

    public LojaAdminSaida ComAssinatura(EstadoAssinatura e) => this with
    {
        Plano = e.Plano?.Nome,
        SituacaoAssinatura = e.Situacao.ToString(),
        StatusAssinatura = (e.LojaOriginal ? Domain.Lojas.StatusAssinatura.Isenta : e.Assinatura?.Status ?? Domain.Lojas.StatusAssinatura.Isenta).ToString(),
        VenceEm = e.Vencimento,
        MpStatus = e.Assinatura?.MpStatus
    };
}

/// <summary>
/// Mudança na assinatura feita pelo administrador. Acao: plano (troca o plano), cortesia (até Ate, vazio = sem fim),
/// estender_teste (mais Dias de teste), isentar (sem mensalidade nem limites), cobrar (volta à cobrança normal).
/// </summary>
public record AssinaturaAdminEntrada(string? Acao, string? Plano, int? Dias, DateTimeOffset? Ate, string? Motivo);

public record SuspenderEntrada(string? Motivo);

/// <summary>
/// LimiteRespostasIAMes vazio: padrão da plataforma; 0: sem limite. NovaSenhaDono vazia mantém a senha; preenchida,
/// redefine a senha do dono (ele esqueceu) e encerra as sessões abertas dele.
/// </summary>
public record EditarLojaEntrada(string? Nome, string? Slug, string? Segmento, string? NomeDono, string? EmailDono, int? LimiteRespostasIAMes = null,
    string? NovaSenhaDono = null);

/// <summary>Para excluir, o administrador digita o endereço (slug) da loja: evita apagar a loja errada.</summary>
public record ExcluirLojaEntrada(string? Confirmacao);

/// <summary>Administrador da plataforma: e-mail listado em Plataforma__Admins (conta do Lucas).</summary>
public class AdminPlataformaRequisito : IAuthorizationRequirement;

public class AdminPlataformaHandler(IOptionsMonitor<PlataformaOptions> opcoes) : AuthorizationHandler<AdminPlataformaRequisito>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, AdminPlataformaRequisito requisito)
    {
        if (opcoes.CurrentValue.EhAdmin(context.User.FindFirstValue(ClaimTypes.Email)))
            context.Succeed(requisito);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Painel do administrador da plataforma: todas as lojas, uso dos últimos 30 dias, suspender, reativar e ativar à
/// mão (quando o e-mail de confirmação não chegou). Só lê números agregados: não abre conversa nem cliente de loja.
/// </summary>
public static class AdminEndpoints
{
    public const string PoliticaAdmin = "AdminPlataforma";

    public static void MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/admin").WithTags("Administração da plataforma").RequireAuthorization(PoliticaAdmin);
        grupo.MapAdminPainelEndpoints();

        grupo.MapGet("/lojas", async (AppDbContext db, CredenciaisDaLoja credenciais, ServicoLimiteIa limiteIa, ServicoAssinatura assinaturas, CancellationToken ct) =>
        {
            var desde = DateTimeOffset.UtcNow.AddDays(-30);
            var diaDesde = DateOnly.FromDateTime(desde.UtcDateTime);
            var acessos = await db.Usuarios.IgnoreQueryFilters().Where(u => u.UltimoAcessoEm != null).GroupBy(u => u.LojaId)
                .Select(g => new { g.Key, Ultimo = g.Max(u => u.UltimoAcessoEm) }).ToDictionaryAsync(x => x.Key, x => x.Ultimo, ct);
            var usoIa = await db.UsosIa.IgnoreQueryFilters().Where(u => u.Dia >= diaDesde).GroupBy(u => u.LojaId)
                .Select(g => new { g.Key, Respostas = g.Sum(u => u.Respostas), Tokens = g.Sum(u => u.TokensEntrada + u.TokensSaida), Falhas = g.Sum(u => u.Falhas) })
                .ToDictionaryAsync(x => x.Key, ct);
            var iaMes = await limiteIa.RespostasDoMesAsync(DateTimeOffset.UtcNow, ct);
            var lojas = await db.Lojas.AsNoTracking().OrderByDescending(l => l.CriadoEm).ToListAsync(ct);
            var donos = (await db.Usuarios.IgnoreQueryFilters().AsNoTracking().Where(u => u.Papel == Papel.Dono)
                    .OrderBy(u => u.CriadoEm).Select(u => new { u.LojaId, u.Nome, u.Email, u.EmailConfirmadoEm }).ToListAsync(ct))
                .GroupBy(u => u.LojaId).ToDictionary(g => g.Key, g => g.First());
            var usuarios = await db.Usuarios.IgnoreQueryFilters().GroupBy(u => u.LojaId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
            var produtos = await db.Especies.IgnoreQueryFilters().Where(e => e.Ativo).GroupBy(e => e.LojaId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
            var conversas = await db.Conversas.IgnoreQueryFilters().Where(c => !c.Simulada && c.UltimaMensagemEm >= desde)
                .GroupBy(c => c.LojaId).Select(g => new { g.Key, N = g.Count(), Ultima = g.Max(c => c.UltimaMensagemEm) }).ToDictionaryAsync(x => x.Key, ct);
            var pedidos = await db.Pedidos.IgnoreQueryFilters().Where(p => p.CriadoEm >= desde)
                .GroupBy(p => p.LojaId)
                .Select(g => new { g.Key, N = g.Count(), Vendido = g.Where(p => p.Status == StatusPedido.Pago).Sum(p => p.Total) })
                .ToDictionaryAsync(x => x.Key, ct);
            var credenciaisPorLoja = await db.CredenciaisLoja.IgnoreQueryFilters().GroupBy(c => c.LojaId)
                .Select(g => new { g.Key, Tipos = g.Select(c => c.Tipo).ToList() }).ToDictionaryAsync(x => x.Key, x => x.Tipos, ct);
            var original = await credenciais.LojaOriginalAsync(ct);
            var planos = await assinaturas.TodasAsync(ct);
            var agora = DateTimeOffset.UtcNow;

            return lojas.Select(l =>
            {
                var dono = donos.GetValueOrDefault(l.Id);
                var conv = conversas.GetValueOrDefault(l.Id);
                var ped = pedidos.GetValueOrDefault(l.Id);
                var cred = credenciaisPorLoja.GetValueOrDefault(l.Id) ?? [];
                return new LojaAdminSaida(l.Id, l.Nome, l.Slug, l.Segmento, l.Status.ToString(), l.MotivoSuspensao, l.CriadoEm,
                    dono?.Nome, dono?.Email, dono?.EmailConfirmadoEm is not null, usuarios.GetValueOrDefault(l.Id), produtos.GetValueOrDefault(l.Id),
                    conv?.N ?? 0, ped?.N ?? 0, ped?.Vendido ?? 0, conv?.Ultima,
                    cred.Contains(TipoCredencial.WhatsApp), cred.Contains(TipoCredencial.MercadoPago), l.Id == original)
                {
                    UltimoAcessoEm = acessos.GetValueOrDefault(l.Id),
                    RespostasRobo30Dias = usoIa.GetValueOrDefault(l.Id)?.Respostas ?? 0,
                    TokensIa30Dias = usoIa.GetValueOrDefault(l.Id)?.Tokens ?? 0,
                    FalhasIa30Dias = usoIa.GetValueOrDefault(l.Id)?.Falhas ?? 0,
                    RespostasIaMes = iaMes.GetValueOrDefault(l.Id),
                    LimiteIaMes = limiteIa.LimitePara(l.LimiteRespostasIAMes, planos.GetValueOrDefault(l.Id), l.Id == original),
                    LimiteIaProprio = l.LimiteRespostasIAMes,
                }.ComAssinatura(ServicoAssinatura.Calcular(planos.GetValueOrDefault(l.Id), l.Id == original, agora, assinaturas.DiasCarencia));
            }).ToList();
        });

        grupo.MapPost("/lojas/{id:guid}/suspender", async (Guid id, SuspenderEntrada e, AppDbContext db, ClaimsPrincipal user, ILoggerFactory logs, CancellationToken ct) =>
        {
            var loja = await db.Lojas.FirstOrDefaultAsync(l => l.Id == id, ct);
            if (loja is null)
                return Results.NotFound();
            // Não deixa o administrador trancar a própria loja (e a si mesmo) do lado de fora.
            if (Guid.TryParse(user.FindFirstValue(Comum.LojaAtualDaRequisicao.ClaimLoja), out var propria) && propria == id)
                return Results.Problem("Você não pode suspender a sua própria loja.", statusCode: StatusCodes.Status422UnprocessableEntity);
            loja.Status = StatusLoja.Suspensa;
            loja.MotivoSuspensao = string.IsNullOrWhiteSpace(e.Motivo) ? null : e.Motivo.Trim()[..Math.Min(e.Motivo.Trim().Length, 300)];
            loja.SuspensaEm = DateTimeOffset.UtcNow;
            Auditar(db, user, AcaoAdmin.Suspender, loja.Id, loja.Slug, loja.MotivoSuspensao);
            await db.SaveChangesAsync(ct);
            logs.CreateLogger("Admin").LogWarning("Loja {Slug} suspensa por {Admin}: {Motivo}", loja.Slug, user.FindFirstValue(ClaimTypes.Email), loja.MotivoSuspensao);
            return Results.NoContent();
        });

        grupo.MapPut("/lojas/{id:guid}", async (Guid id, EditarLojaEntrada e, AppDbContext db, ClaimsPrincipal user, ILoggerFactory logs, CancellationToken ct) =>
        {
            var loja = await db.Lojas.FirstOrDefaultAsync(l => l.Id == id, ct);
            if (loja is null)
                return Results.NotFound();
            var nome = e.Nome?.Trim() ?? "";
            var slug = e.Slug?.Trim().ToLowerInvariant() ?? "";
            var segmento = string.IsNullOrWhiteSpace(e.Segmento) ? null : e.Segmento.Trim();
            var nomeDono = e.NomeDono?.Trim() ?? "";
            var email = e.EmailDono?.Trim().ToLowerInvariant() ?? "";

            string? erro = null;
            if (nome.Length is < 2 or > 120) erro = "O nome da loja precisa ter de 2 a 120 letras.";
            else if (segmento is { Length: > 60 }) erro = "O tipo de loja pode ter até 60 letras.";
            else if (e.LimiteRespostasIAMes is < 0 or > 1_000_000) erro = "O limite da IA vai de 0 (sem limite) a 1.000.000 respostas por mês.";
            else if (slug != loja.Slug) erro = RegrasCadastro.ValidarSlug(slug);
            if (erro is not null)
                return Results.Problem(erro, statusCode: StatusCodes.Status422UnprocessableEntity);
            if (slug != loja.Slug && await db.Lojas.AnyAsync(l => l.Slug == slug && l.Id != id, ct))
                return Results.Problem("Este endereço já é de outra loja.", statusCode: StatusCodes.Status409Conflict);

            var dono = await db.Usuarios.IgnoreQueryFilters().Where(u => u.LojaId == id && u.Papel == Papel.Dono)
                .OrderBy(u => u.CriadoEm).FirstOrDefaultAsync(ct);
            if (dono is not null)
            {
                if (nomeDono.Length is < 2 or > 120)
                    return Results.Problem("O nome do dono precisa ter de 2 a 120 letras.", statusCode: StatusCodes.Status422UnprocessableEntity);
                if (!RegrasCadastro.EmailValido(email))
                    return Results.Problem("Informe um e-mail válido para o dono.", statusCode: StatusCodes.Status422UnprocessableEntity);
                if (email != dono.Email && await db.Usuarios.IgnoreQueryFilters().AnyAsync(u => u.Email == email && u.Id != dono.Id, ct))
                    return Results.Problem("Este e-mail já é de outro usuário.", statusCode: StatusCodes.Status409Conflict);
                if (!string.IsNullOrEmpty(e.NovaSenhaDono) && RegrasUsuario.ValidarSenha(e.NovaSenhaDono) is { } erroSenha)
                    return Results.Problem(erroSenha, statusCode: StatusCodes.Status422UnprocessableEntity);
                dono.Nome = nomeDono;
                dono.Email = email;
            }

            var slugAntigo = loja.Slug;
            var mudancas = new List<string>();
            if (loja.Nome != nome) mudancas.Add($"nome: {loja.Nome} → {nome}");
            if (slugAntigo != slug) mudancas.Add($"endereço: {slugAntigo} → {slug}");
            if (loja.Segmento != segmento) mudancas.Add($"tipo: {loja.Segmento ?? "—"} → {segmento ?? "—"}");
            if (loja.LimiteRespostasIAMes != e.LimiteRespostasIAMes)
                mudancas.Add($"limite da IA: {loja.LimiteRespostasIAMes?.ToString() ?? "padrão"} → {e.LimiteRespostasIAMes?.ToString() ?? "padrão"}");
            if (dono is not null && db.Entry(dono).Property(u => u.Nome).IsModified) mudancas.Add("nome do dono");
            if (dono is not null && db.Entry(dono).Property(u => u.Email).IsModified) mudancas.Add("e-mail do dono");
            if (dono is not null && !string.IsNullOrEmpty(e.NovaSenhaDono))
            {
                // O carimbo da sessão deriva do hash: a senha nova derruba as sessões abertas do dono.
                dono.SenhaHash = new Microsoft.AspNetCore.Identity.PasswordHasher<Usuario>().HashPassword(dono, e.NovaSenhaDono);
                mudancas.Add("senha do dono redefinida");
            }
            loja.Nome = nome;
            loja.Slug = slug;
            loja.Segmento = segmento;
            loja.LimiteRespostasIAMes = e.LimiteRespostasIAMes;
            Auditar(db, user, AcaoAdmin.Editar, loja.Id, slug, mudancas.Count == 0 ? "sem mudanças" : string.Join("; ", mudancas));
            await db.SaveChangesAsync(ct);
            logs.CreateLogger("Admin").LogWarning("Loja {Slug} (antes {SlugAntigo}) editada por {Admin}", slug, slugAntigo, user.FindFirstValue(ClaimTypes.Email));
            return Results.NoContent();
        });

        // Apaga a loja e tudo dela (produtos, conversas, pedidos, usuários, credenciais). Não tem volta.
        grupo.MapPost("/lojas/{id:guid}/excluir", async (Guid id, ExcluirLojaEntrada e, AppDbContext db, CredenciaisDaLoja credenciais, ClaimsPrincipal user, ILoggerFactory logs, CancellationToken ct) =>
        {
            var loja = await db.Lojas.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, ct);
            if (loja is null)
                return Results.NotFound();
            if (Guid.TryParse(user.FindFirstValue(Comum.LojaAtualDaRequisicao.ClaimLoja), out var propria) && propria == id)
                return Results.Problem("Você não pode excluir a sua própria loja.", statusCode: StatusCodes.Status422UnprocessableEntity);
            if (await credenciais.LojaOriginalAsync(ct) == id)
                return Results.Problem("A loja original (que usa as chaves do servidor) não pode ser excluída por aqui.", statusCode: StatusCodes.Status422UnprocessableEntity);
            if (!string.Equals(e.Confirmacao?.Trim(), loja.Slug, StringComparison.Ordinal))
                return Results.Problem($"Para confirmar, digite o endereço da loja: {loja.Slug}", statusCode: StatusCodes.Status422UnprocessableEntity);

            var linhas = await ExclusaoDeLoja.ExcluirAsync(db, id, ct);
            Auditar(db, user, AcaoAdmin.Excluir, id, loja.Slug, $"{loja.Nome} ({linhas} linhas apagadas)");
            await db.SaveChangesAsync(ct);
            logs.CreateLogger("Admin").LogWarning("Loja {Slug} EXCLUÍDA por {Admin} ({Linhas} linhas apagadas)", loja.Slug, user.FindFirstValue(ClaimTypes.Email), linhas);
            return Results.NoContent();
        });

        // Plano, cortesia, mais dias de teste, isentar ou voltar à cobrança normal.
        grupo.MapPost("/lojas/{id:guid}/assinatura", async (Guid id, AssinaturaAdminEntrada e, AppDbContext db, CredenciaisDaLoja credenciais,
            ICobrancaMercadoPago mp, ClaimsPrincipal user, ILoggerFactory logs, CancellationToken ct) =>
        {
            var loja = await db.Lojas.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, ct);
            if (loja is null)
                return Results.NotFound();
            if (await credenciais.LojaOriginalAsync(ct) == id)
                return Results.Problem("A loja original é sempre isenta.", statusCode: StatusCodes.Status422UnprocessableEntity);
            var agora = DateTimeOffset.UtcNow;
            var a = await db.Assinaturas.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.LojaId == id, ct);
            var nova = a is null;
            a ??= new Assinatura { LojaId = id, Status = StatusAssinatura.Isenta };
            var antes = $"{a.Status}/{a.Plano}";
            PlanoId? plano = Enum.TryParse<PlanoId>(e.Plano, true, out var p) ? p : null;
            var motivo = string.IsNullOrWhiteSpace(e.Motivo) ? null : e.Motivo.Trim()[..Math.Min(e.Motivo.Trim().Length, 300)];
            string detalhe;
            switch (e.Acao)
            {
                case "plano" when plano is { } novoPlano:
                    a.Plano = novoPlano;
                    // Saindo de isenta: começa um teste de 7 dias no plano escolhido.
                    if (a.Status == StatusAssinatura.Isenta)
                    {
                        a.Status = StatusAssinatura.Teste;
                        a.TesteAte = agora.AddDays(RegrasAssinatura.DiasTeste);
                    }
                    // Já paga pelo Mercado Pago: a próxima cobrança vem com o valor do plano novo.
                    if (a.MpAssinaturaId is { } mpId && a.MpStatus == "authorized" && mp.Configurado)
                    {
                        try
                        {
                            await mp.AlterarValorAsync(mpId, ServicoCobranca.Motivo(Planos.De(novoPlano), loja.Nome), Planos.De(novoPlano).Preco, ct);
                        }
                        catch (Exception ex) when (ex is Domain.Estoque.RegraException or HttpRequestException)
                        {
                            return Results.Problem($"O Mercado Pago não aceitou o valor novo: {ex.Message}", statusCode: StatusCodes.Status502BadGateway);
                        }
                    }
                    detalhe = $"plano: {Planos.De(novoPlano).Nome}";
                    break;
                case "cortesia":
                    if (e.Ate is { } ate && ate <= agora)
                        return Results.Problem("A data da cortesia precisa ser no futuro.", statusCode: StatusCodes.Status422UnprocessableEntity);
                    a.Status = StatusAssinatura.Cortesia;
                    a.CortesiaAte = e.Ate;
                    a.MotivoCortesia = motivo;
                    if (plano is { } pc) a.Plano = pc;
                    detalhe = $"cortesia {(e.Ate is { } d ? "até " + d.ToOffset(TimeSpan.FromHours(-3)).ToString("dd/MM/yyyy") : "sem fim")} no {Planos.De(a.Plano).Nome}" + (motivo is null ? "" : $" ({motivo})");
                    break;
                case "estender_teste" when e.Dias is >= 1 and <= 90:
                    a.Status = StatusAssinatura.Teste;
                    a.TesteAte = (a.TesteAte > agora ? a.TesteAte.Value : agora).AddDays(e.Dias.Value);
                    if (plano is { } pt) a.Plano = pt;
                    detalhe = $"teste +{e.Dias} dias (até {a.TesteAte.Value.ToOffset(TimeSpan.FromHours(-3)):dd/MM/yyyy})";
                    break;
                case "isentar":
                    a.Status = StatusAssinatura.Isenta;
                    detalhe = "isenta" + (motivo is null ? "" : $" ({motivo})");
                    break;
                case "cobrar":
                    // Volta à cobrança normal: vale o que já foi pago; sem nada pago, ganha os dias informados (padrão 7) de teste.
                    if (a.PagoAte > agora)
                        a.Status = a.MpStatus == "cancelled" ? StatusAssinatura.Cancelada : StatusAssinatura.Ativa;
                    else
                    {
                        a.Status = StatusAssinatura.Teste;
                        a.TesteAte = agora.AddDays(Math.Clamp(e.Dias ?? RegrasAssinatura.DiasTeste, 0, 90));
                    }
                    a.CortesiaAte = null;
                    detalhe = "volta à cobrança normal";
                    break;
                default:
                    return Results.Problem("Ação inválida: use plano, cortesia, estender_teste (1 a 90 dias), isentar ou cobrar.", statusCode: StatusCodes.Status422UnprocessableEntity);
            }
            a.AtualizadoEm = agora;
            if (nova)
                db.Assinaturas.Add(a);
            Auditar(db, user, AcaoAdmin.Assinatura, id, loja.Slug, $"{antes} → {detalhe}");
            await db.SaveChangesAsync(ct);
            logs.CreateLogger("Admin").LogWarning("Assinatura da loja {Slug} mudada por {Admin}: {Detalhe}", loja.Slug, user.FindFirstValue(ClaimTypes.Email), detalhe);
            return Results.NoContent();
        });

        // Reativar uma suspensa, ou ativar à mão uma que não confirmou o e-mail.
        grupo.MapPost("/lojas/{id:guid}/ativar", async (Guid id, AppDbContext db, ClaimsPrincipal user, ILoggerFactory logs, CancellationToken ct) =>
        {
            var loja = await db.Lojas.FirstOrDefaultAsync(l => l.Id == id, ct);
            if (loja is null)
                return Results.NotFound();
            var antes = loja.Status;
            if (antes == StatusLoja.AguardandoConfirmacao)
                await RegrasDoTeste.ComecarAsync(db, loja.Id, DateTimeOffset.UtcNow, ct);
            loja.Status = StatusLoja.Ativa;
            loja.MotivoSuspensao = null;
            loja.SuspensaEm = null;
            Auditar(db, user, AcaoAdmin.Ativar, loja.Id, loja.Slug, antes == StatusLoja.Suspensa ? "reativada" : "ativada à mão");
            await db.SaveChangesAsync(ct);
            logs.CreateLogger("Admin").LogWarning("Loja {Slug} ativada por {Admin}", loja.Slug, user.FindFirstValue(ClaimTypes.Email));
            return Results.NoContent();
        });
    }

    /// <summary>Grava na auditoria o que o administrador fez. Quem chama salva junto com a mudança.</summary>
    public static void Auditar(AppDbContext db, ClaimsPrincipal user, string acao, Guid? lojaId, string? slug, string? detalhe) =>
        db.AuditoriaAdmin.Add(new AuditoriaAdmin
        {
            AdminEmail = user.FindFirstValue(ClaimTypes.Email) ?? "?",
            Acao = acao,
            LojaAlvoId = lojaId,
            LojaAlvoSlug = slug,
            Detalhe = detalhe is { Length: > 500 } ? detalhe[..500] : detalhe
        });
}
