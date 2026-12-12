using Microsoft.Extensions.Options;
using SistemaVendas.Infrastructure.Seguranca;

namespace SistemaVendas.Api.Endpoints;

/// <summary>
/// Política de privacidade e termos de uso. As páginas ficam no site da LAG CHAT (frontend/site, servido pelo
/// Cloudflare Pages); aqui só redirecionamos, para que endereços antigos (ex.: onrender.com/privacidade, já
/// cadastrados na Meta) continuem levando ao texto atual.
/// </summary>
public static class PaginasPublicasEndpoints
{
    public static void MapPaginasPublicasEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/privacidade", (IOptions<PlataformaOptions> p) => Results.Redirect(NoSite(p.Value, "/privacidade"), permanent: true))
            .ExcludeFromDescription();
        app.MapGet("/termos", (IOptions<PlataformaOptions> p) => Results.Redirect(NoSite(p.Value, "/termos"), permanent: true))
            .ExcludeFromDescription();
    }

    /// <summary>Mesmo domínio do painel (Plataforma__UrlPainel), sem o "/painel".</summary>
    public static string NoSite(PlataformaOptions plataforma, string caminho)
    {
        var painel = new Uri(plataforma.UrlPainel);
        return $"{painel.Scheme}://{painel.Authority}{caminho}";
    }
}
