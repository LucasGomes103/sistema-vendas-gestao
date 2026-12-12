using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace SistemaVendas.Api.Tests.Isolamento;

/// <summary>Assistente de configuração: checklist por loja, confirmar, pular, concluir e dados da loja.</summary>
public class AssistenteTests(BancoDeTeste banco) : IClassFixture<BancoDeTeste>
{
    private WebApplicationFactory<Program> Fabrica() => new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
        .UseEnvironment("Testing")
        .UseSetting("Banco:MigrarAoIniciar", "false")
        .UseSetting("ConnectionStrings:Banco", banco.Conexao));

    private static async Task<HttpClient> EntrarAsync(WebApplicationFactory<Program> app, LojaDeTeste loja)
    {
        var client = app.CreateClient();
        (await client.PostAsJsonAsync("/api/v1/auth/login", new { email = loja.EmailDono, senha = BancoDeTeste.Senha })).EnsureSuccessStatusCode();
        return client;
    }

    private static JsonElement Passo(JsonElement saida, string id) =>
        saida.GetProperty("passos").EnumerateArray().Single(p => p.GetProperty("id").GetString() == id);

    [FactComBanco]
    public async Task Checklist_marca_sozinho_e_o_dono_confirma_pula_e_conclui()
    {
        await using var app = Fabrica();
        var a = await EntrarAsync(app, banco.A);

        var inicio = await a.GetFromJsonAsync<JsonElement>("/api/v1/config/assistente");
        Assert.False(inicio.GetProperty("concluido").GetBoolean());
        Assert.True(Passo(inicio, "produtos").GetProperty("feito").GetBoolean()); // a loja de teste tem lote liberado
        Assert.False(Passo(inicio, "loja").GetProperty("feito").GetBoolean());
        Assert.False(Passo(inicio, "whatsapp").GetProperty("feito").GetBoolean());
        Assert.False(Passo(inicio, "simulador").GetProperty("feito").GetBoolean());

        // Passo automático não se confirma na mão.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await a.PostAsJsonAsync("/api/v1/config/assistente/produtos/confirmar", new { })).StatusCode);

        var robo = await (await a.PostAsJsonAsync("/api/v1/config/assistente/robo/confirmar", new { })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(Passo(robo, "robo").GetProperty("feito").GetBoolean());

        var pulou = await (await a.PostAsJsonAsync("/api/v1/config/assistente/whatsapp/pular", new { pular = true })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(Passo(pulou, "whatsapp").GetProperty("pulado").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await a.PostAsJsonAsync("/api/v1/config/assistente/xyz/pular", new { pular = true })).StatusCode);

        var fim = await (await a.PostAsJsonAsync("/api/v1/config/assistente/concluir", new { })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(fim.GetProperty("concluido").GetBoolean());

        // A outra loja não vê nada disso.
        var b = await EntrarAsync(app, banco.B);
        var outra = await b.GetFromJsonAsync<JsonElement>("/api/v1/config/assistente");
        Assert.False(outra.GetProperty("concluido").GetBoolean());
        Assert.False(Passo(outra, "robo").GetProperty("feito").GetBoolean());
        Assert.False(Passo(outra, "whatsapp").GetProperty("pulado").GetBoolean());

        var reaberto = await (await a.PostAsJsonAsync("/api/v1/config/assistente/reabrir", new { })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(reaberto.GetProperty("concluido").GetBoolean());
        Assert.True(Passo(reaberto, "robo").GetProperty("feito").GetBoolean());
    }

    [FactComBanco]
    public async Task Dados_da_loja_salvam_confirmam_o_passo_e_renovam_o_nome_no_menu()
    {
        await using var app = Fabrica();
        var b = await EntrarAsync(app, banco.B);

        var atual = await b.GetFromJsonAsync<JsonElement>("/api/v1/config/loja");
        Assert.Equal(banco.B.Slug, atual.GetProperty("slug").GetString());

        var invalido = await b.PutAsJsonAsync("/api/v1/config/loja", new { nome = "Loja B", segmento = "Roupas", horarioInicio = "18:00", horarioFim = "09:00" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalido.StatusCode);

        var ok = await b.PutAsJsonAsync("/api/v1/config/loja", new { nome = "Moda da B", segmento = "Roupas", horarioInicio = "08:30", horarioFim = "18:00" });
        ok.EnsureSuccessStatusCode();
        var salvo = await ok.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("08:30", salvo.GetProperty("horarioInicio").GetString());

        var eu = await b.GetFromJsonAsync<JsonElement>("/api/v1/auth/eu");
        Assert.Equal("Moda da B", eu.GetProperty("loja").GetString());

        var checklist = await b.GetFromJsonAsync<JsonElement>("/api/v1/config/assistente");
        Assert.True(Passo(checklist, "loja").GetProperty("feito").GetBoolean());
    }
}
