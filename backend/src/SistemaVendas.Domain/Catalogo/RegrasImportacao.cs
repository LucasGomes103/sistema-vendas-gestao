using System.Globalization;

namespace SistemaVendas.Domain.Catalogo;

/// <summary>Um produto para cadastrar de uma vez com o estoque inicial (assistente de configuração).</summary>
public record ProdutoRapido(string Nome, decimal Preco, int Quantidade);

/// <summary>Linha da planilha que não deu para ler, com o número da linha como o dono vê (a partir de 1).</summary>
public record ErroDeLinha(int Linha, string Erro);

/// <summary>
/// Lê produtos colados de uma planilha (Excel, Google Planilhas): uma linha por produto, colunas nome, preço e
/// quantidade separadas por tabulação (o que o Excel copia) ou ponto e vírgula. Preço no jeito brasileiro ("R$ 1.234,50")
/// ou com ponto ("12.50"). Uma primeira linha de títulos é ignorada.
/// </summary>
public static class RegrasImportacao
{
    public const int MaximoDeLinhas = 300;

    public static (List<ProdutoRapido> Produtos, List<ErroDeLinha> Erros) Ler(string? texto)
    {
        var produtos = new List<ProdutoRapido>();
        var erros = new List<ErroDeLinha>();
        var linhas = (texto ?? "").Replace("\r", "").Split('\n');
        if (linhas.Count(l => !string.IsNullOrWhiteSpace(l)) > MaximoDeLinhas + 1)
        {
            erros.Add(new ErroDeLinha(0, $"Cole no máximo {MaximoDeLinhas} produtos de cada vez."));
            return (produtos, erros);
        }

        for (var i = 0; i < linhas.Length; i++)
        {
            var linha = linhas[i];
            if (string.IsNullOrWhiteSpace(linha))
                continue;
            var colunas = linha.Split(linha.Contains('\t') ? '\t' : ';').Select(c => c.Trim()).ToArray();
            var nome = colunas[0];
            var preco = colunas.Length > 1 ? LerPreco(colunas[1]) : null;
            var qtdTexto = colunas.Length > 2 ? colunas[2] : "0";
            var quantidade = int.TryParse(qtdTexto.Replace(".", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out var q) ? q : (int?)null;

            // Títulos ("Produto | Preço | Quantidade") na primeira linha com texto.
            if (produtos.Count == 0 && erros.Count == 0 && preco is null && colunas.Length > 1)
                continue;

            var erro = Validar(nome, preco, quantidade, colunas.Length);
            if (erro is not null)
                erros.Add(new ErroDeLinha(i + 1, erro));
            else
                produtos.Add(new ProdutoRapido(nome, preco!.Value, quantidade!.Value));
        }
        return (produtos, erros);
    }

    /// <summary>Confere um produto (da planilha ou do formulário). Nulo = ok.</summary>
    public static string? Validar(string? nome, decimal? preco, int? quantidade, int colunas = 3)
    {
        if (string.IsNullOrWhiteSpace(nome)) return "Falta o nome.";
        if (nome.Trim().Length > 120) return "Nome com mais de 120 letras.";
        if (colunas < 2 || preco is null) return "Preço não reconhecido (ex.: 19,90).";
        if (preco < 0) return "Preço não pode ser negativo.";
        if (quantidade is null) return "Quantidade não reconhecida (só números inteiros).";
        if (quantidade is < 0 or > 100_000) return "Quantidade precisa ficar entre 0 e 100.000.";
        return null;
    }

    /// <summary>"R$ 1.234,50" → 1234.50; "12.5" → 12.5; "abc" → nulo.</summary>
    public static decimal? LerPreco(string? texto)
    {
        var t = new string((texto ?? "").Where(c => char.IsDigit(c) || c is ',' or '.' or '-').ToArray());
        if (t.Length == 0 || !t.Any(char.IsDigit))
            return null;
        if (t.Contains(','))
            t = t.Replace(".", "").Replace(',', '.');
        else if (t.Count(c => c == '.') > 1 || (t.LastIndexOf('.') is var p and >= 0 && t.Length - p - 1 == 3))
            t = t.Replace(".", ""); // "1.234" ou "1.234.567": ponto de milhar
        return decimal.TryParse(t, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? Math.Round(v, 2) : null;
    }
}
