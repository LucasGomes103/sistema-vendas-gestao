using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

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

/// <summary>Cadastro rápido de produtos com estoque, numa loja nova sem nada (o produto entra na vitrine na hora).</summary>
public class ProdutosRapidosTests(BancoDeTeste banco) : IClassFixture<BancoDeTeste>
{
    [FactComBanco]
    public async Task Cria_produtos_com_estoque_num_local_padrao_e_nao_salva_nada_com_erro()
    {
        // Loja nova, sem produto nem local.
        var loja = new SistemaVendas.Domain.Lojas.Loja { Nome = "Moda Nova", Slug = "moda-nova", Segmento = "Roupas" };
        var lojaId = loja.Id;
        await using (var db = banco.Criar(null))
        {
            db.Lojas.Add(loja);
            var dono = new SistemaVendas.Domain.Lojas.Usuario { LojaId = lojaId, Nome = "Dona", Email = "dona@moda.teste", Papel = SistemaVendas.Domain.Lojas.Papel.Dono };
            dono.SenhaHash = new Microsoft.AspNetCore.Identity.PasswordHasher<SistemaVendas.Domain.Lojas.Usuario>().HashPassword(dono, BancoDeTeste.Senha);
            db.Usuarios.Add(dono);
            await db.SaveChangesAsync();
        }

        await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
            .UseEnvironment("Testing")
            .UseSetting("Banco:MigrarAoIniciar", "false")
            .UseSetting("ConnectionStrings:Banco", banco.Conexao));
        var client = app.CreateClient();
        (await client.PostAsJsonAsync("/api/v1/auth/login", new { email = "dona@moda.teste", senha = BancoDeTeste.Senha })).EnsureSuccessStatusCode();

        var erro = await client.PostAsJsonAsync("/api/v1/config/assistente/produtos", new { planilha = "Camiseta;49,90;10\nCalça;caro;2" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, erro.StatusCode);
        var corpo = await erro.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, corpo.GetProperty("erros")[0].GetProperty("linha").GetInt32());
        Assert.Empty(await client.GetFromJsonAsync<JsonElement[]>("/api/v1/especies") ?? []);

        var ok = await client.PostAsJsonAsync("/api/v1/config/assistente/produtos", new { planilha = "Produto\tPreço\tQtd\nCamiseta\t49,90\t10\nBoné\t35\t0" });
        ok.EnsureSuccessStatusCode();
        var r = await ok.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, r.GetProperty("criados").GetInt32());
        Assert.Equal(1, r.GetProperty("comEstoque").GetInt32());

        // Nome repetido só soma estoque, pelo formulário.
        var mais = await (await client.PostAsJsonAsync("/api/v1/config/assistente/produtos",
            new { itens = new[] { new { nome = "camiseta", preco = 49.9, quantidade = 5 } } })).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, mais.GetProperty("criados").GetInt32());

        // A vitrine pública já mostra a camiseta com 15 (o boné sem saldo fica de fora).
        var vitrine = await client.GetFromJsonAsync<JsonElement>("/api/v1/public/moda-nova/catalogo");
        var texto = vitrine.GetRawText();
        Assert.Contains("Camiseta", texto);
        Assert.DoesNotContain("Boné", texto);

        var checklist = await client.GetFromJsonAsync<JsonElement>("/api/v1/config/assistente");
        Assert.True(checklist.GetProperty("passos").EnumerateArray().Single(p => p.GetProperty("id").GetString() == "produtos").GetProperty("feito").GetBoolean());

        await using var leitura = banco.Criar(lojaId);
        var local = Assert.Single(await leitura.Tanques.ToListAsync());
        Assert.Equal("Estoque da loja", local.Nome);
    }
}
