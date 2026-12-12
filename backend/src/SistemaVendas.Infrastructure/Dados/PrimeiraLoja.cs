using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SistemaVendas.Domain.Lojas;

namespace SistemaVendas.Infrastructure.Dados;

/// <summary>
/// Em produção, cria a loja e o usuário dono na primeira subida, a partir da configuração
/// (PrimeiraLoja:Nome, Slug, DonoNome, DonoEmail, DonoSenha). Depois disso não faz mais nada.
/// </summary>
public static class PrimeiraLoja
{
    public static async Task CriarSeNecessarioAsync(AppDbContext db, IConfiguration config, ILogger logger, CancellationToken ct = default)
    {
        if (await db.Lojas.AnyAsync(ct))
            return;

        var secao = config.GetSection("PrimeiraLoja");
        var nome = secao["Nome"];
        var slug = secao["Slug"];
        var email = secao["DonoEmail"]?.Trim().ToLowerInvariant();
        var senha = secao["DonoSenha"];

        if (string.IsNullOrWhiteSpace(nome) || string.IsNullOrWhiteSpace(slug) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(senha))
        {
            logger.LogWarning("Banco vazio e PrimeiraLoja não configurada: ninguém consegue entrar no painel ainda.");
            return;
        }

        if (EhLoginDeDemonstracao(email, senha))
        {
            logger.LogError("PrimeiraLoja usa o login de demonstração ({Email}): em produção a loja não é criada com ele. "
                + "Troque PrimeiraLoja__DonoEmail e PrimeiraLoja__DonoSenha.", email);
            return;
        }

        var loja = new Loja { Nome = nome.Trim(), Slug = slug.Trim().ToLowerInvariant(), Segmento = secao["Segmento"] is { Length: > 0 } seg ? seg.Trim() : null };
        db.Lojas.Add(loja);

        var dono = new Usuario { LojaId = loja.Id, Nome = secao["DonoNome"] ?? "Dono", Email = email, Papel = Papel.Dono };
        dono.SenhaHash = new PasswordHasher<Usuario>().HashPassword(dono, senha);
        db.Usuarios.Add(dono);

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Loja {Loja} criada com o usuário dono {Email}.", loja.Slug, email);
    }

    /// <summary>
    /// E-mail do domínio de demonstração (@demo.local) ou a senha pública do README. Só existem para desenvolvimento
    /// local: a senha está publicada, então ninguém deve entrar com eles em produção.
    /// </summary>
    public static bool EhLoginDeDemonstracao(string? email, string? senha = null) =>
        (email?.Trim().EndsWith("@demo.local", StringComparison.OrdinalIgnoreCase) ?? false)
        || string.Equals(senha, SeedDesenvolvimento.SenhaDemo, StringComparison.Ordinal);

    /// <summary>
    /// Em produção, avisa no log a cada subida enquanto existir usuário de demonstração (@demo.local) em qualquer loja.
    /// Só avisa: apagar é com o dono, pela tela Usuários, depois de criar o próprio login (assim ninguém fica sem acesso).
    /// </summary>
    public static async Task AvisarLoginDeDemonstracaoAsync(AppDbContext db, ILogger logger, CancellationToken ct = default)
    {
        var demos = await db.Usuarios.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.Email.EndsWith("@demo.local"))
            .Join(db.Lojas, u => u.LojaId, l => l.Id, (u, l) => new { u.Email, Loja = l.Slug, u.Ativo })
            .ToListAsync(ct);
        foreach (var d in demos)
            logger.LogWarning("SEGURANÇA: o login de demonstração {Email} ainda existe na loja {Loja} (ativo: {Ativo}). "
                + "Crie o seu usuário Dono na tela Usuários e exclua o de demonstração.", d.Email, d.Loja, d.Ativo);
    }
}
