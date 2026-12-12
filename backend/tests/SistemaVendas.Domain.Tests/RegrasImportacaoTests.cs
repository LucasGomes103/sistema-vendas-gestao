using SistemaVendas.Domain.Catalogo;

namespace SistemaVendas.Domain.Tests;

public class RegrasImportacaoTests
{
    [Theory]
    [InlineData("19,90", 19.90)]
    [InlineData("R$ 1.234,50", 1234.50)]
    [InlineData("12.5", 12.5)]
    [InlineData("1.234", 1234)]
    [InlineData("30", 30)]
    public void Le_preco_do_jeito_brasileiro_e_com_ponto(string texto, double esperado) =>
        Assert.Equal((decimal)esperado, RegrasImportacao.LerPreco(texto));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    public void Preco_sem_numero_e_nulo(string texto) => Assert.Null(RegrasImportacao.LerPreco(texto));

    [Fact]
    public void Le_planilha_colada_do_excel_e_ignora_os_titulos()
    {
        var (produtos, erros) = RegrasImportacao.Ler("Produto\tPreço\tQuantidade\r\nCamiseta P\tR$ 49,90\t10\n\nBoné\t35\t0\n");

        Assert.Empty(erros);
        Assert.Equal([new ProdutoRapido("Camiseta P", 49.90m, 10), new ProdutoRapido("Boné", 35m, 0)], produtos);
    }

    [Fact]
    public void Aceita_ponto_e_virgula_e_quantidade_vazia_vira_zero()
    {
        var (produtos, erros) = RegrasImportacao.Ler("Ração 1kg;29,90");
        Assert.Empty(erros);
        Assert.Equal(new ProdutoRapido("Ração 1kg", 29.90m, 0), Assert.Single(produtos));
    }

    [Fact]
    public void Aponta_a_linha_com_erro()
    {
        var (_, erros) = RegrasImportacao.Ler("Camiseta;49,90;10\nCalça;caro;2\n;10;1\nMeia;5;muitas");

        Assert.Equal([2, 3, 4], erros.Select(e => e.Linha));
        Assert.Contains("Preço", erros[0].Erro);
        Assert.Contains("nome", erros[1].Erro);
        Assert.Contains("Quantidade", erros[2].Erro);
    }

    [Fact]
    public void Recusa_planilha_grande_demais()
    {
        var texto = string.Join('\n', Enumerable.Range(1, RegrasImportacao.MaximoDeLinhas + 2).Select(i => $"P{i};1;1"));
        var (produtos, erros) = RegrasImportacao.Ler(texto);
        Assert.Empty(produtos);
        Assert.Single(erros);
    }
}
