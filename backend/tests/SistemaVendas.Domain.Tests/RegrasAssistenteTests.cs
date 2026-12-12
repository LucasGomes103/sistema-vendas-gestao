using SistemaVendas.Domain.Lojas;

namespace SistemaVendas.Domain.Tests;

public class RegrasAssistenteTests
{
    private static readonly SituacaoDaLoja Nada = new(false, false, false, false, false, true, false);

    private static PassoAssistente Passo(IEnumerable<PassoAssistente> passos, string id) => passos.Single(p => p.Id == id);

    [Fact]
    public void Loja_nova_comeca_com_tudo_pendente()
    {
        var passos = RegrasAssistente.Passos(new Loja { Nome = "L", Slug = "l" }, Nada);

        Assert.Equal(RegrasAssistente.Ordem, passos.Select(p => p.Id));
        Assert.All(passos, p => Assert.False(p.Feito));
        Assert.False(RegrasAssistente.ProntaParaVender(passos));
        Assert.Equal((0, 7), RegrasAssistente.Contagem(passos));
    }

    [Fact]
    public void Passos_se_marcam_pelo_que_existe_na_loja()
    {
        var passos = RegrasAssistente.Passos(new Loja { Nome = "L", Slug = "l" },
            Nada with { TemProdutoComSaldo = true, WhatsAppConectado = true, CartaoConectado = true, FreteConfigurado = true, TestouNoSimulador = true });

        Assert.True(Passo(passos, RegrasAssistente.Produtos).Feito);
        Assert.True(Passo(passos, RegrasAssistente.Pagamento).Feito);
        Assert.True(Passo(passos, RegrasAssistente.Frete).Feito);
        Assert.True(Passo(passos, RegrasAssistente.Simulador).Feito);
        Assert.False(Passo(passos, RegrasAssistente.Loja).Feito);
        Assert.True(RegrasAssistente.ProntaParaVender(passos));
    }

    [Fact]
    public void Pix_sozinho_ja_conta_como_pagamento()
    {
        var passos = RegrasAssistente.Passos(new Loja { Nome = "L", Slug = "l" }, Nada with { PixPronto = true });
        Assert.True(Passo(passos, RegrasAssistente.Pagamento).Feito);
    }

    [Fact]
    public void Loja_e_robo_dependem_da_confirmacao_do_dono()
    {
        var loja = new Loja { Nome = "L", Slug = "l", AssistenteConfirmados = [RegrasAssistente.Loja, RegrasAssistente.Robo] };
        var passos = RegrasAssistente.Passos(loja, Nada);

        Assert.True(Passo(passos, RegrasAssistente.Loja).Feito);
        Assert.True(Passo(passos, RegrasAssistente.Robo).Feito);
    }

    [Fact]
    public void Pulado_conta_como_resolvido_mas_nao_como_feito()
    {
        var loja = new Loja { Nome = "L", Slug = "l", AssistentePulados = [RegrasAssistente.WhatsApp] };
        var passos = RegrasAssistente.Passos(loja, Nada);

        Assert.True(Passo(passos, RegrasAssistente.WhatsApp).Pulado);
        Assert.Equal(1, RegrasAssistente.Contagem(passos).Resolvidos);
        Assert.False(RegrasAssistente.ProntaParaVender(passos));
    }

    [Fact]
    public void Passo_feito_nao_aparece_como_pulado()
    {
        var loja = new Loja { Nome = "L", Slug = "l", AssistentePulados = [RegrasAssistente.Produtos] };
        var passos = RegrasAssistente.Passos(loja, Nada with { TemProdutoComSaldo = true });
        Assert.False(Passo(passos, RegrasAssistente.Produtos).Pulado);
    }

    [Fact]
    public void Frete_some_da_conta_quando_o_plano_nao_tem_entregas()
    {
        var passos = RegrasAssistente.Passos(new Loja { Nome = "L", Slug = "l" }, Nada with { TemEntregas = false });

        Assert.False(Passo(passos, RegrasAssistente.Frete).Disponivel);
        Assert.Equal(6, RegrasAssistente.Contagem(passos).Total);
    }

    [Fact]
    public void Alternar_nao_repete_e_descarta_passo_desconhecido()
    {
        var lista = RegrasAssistente.Alternar(["robo", "xyz"], "robo", true);
        Assert.Equal(["robo"], lista);
        Assert.Empty(RegrasAssistente.Alternar(lista, "robo", false));
    }
}
