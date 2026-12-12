namespace SistemaVendas.Domain.Lojas;

/// <summary>Um passo do assistente de configuração, como o painel mostra.</summary>
/// <param name="Disponivel">Falso quando o plano da loja não tem o recurso (ex.: entregas no Essencial).</param>
public record PassoAssistente(string Id, string Titulo, bool Feito, bool Pulado, bool Disponivel, bool Obrigatorio);

/// <summary>O que já existe na loja, lido do banco, para decidir os passos feitos sozinhos.</summary>
public record SituacaoDaLoja(bool TemProdutoComSaldo, bool WhatsAppConectado, bool PixPronto, bool CartaoConectado,
    bool FreteConfigurado, bool TemEntregas, bool TestouNoSimulador);

/// <summary>
/// Assistente de configuração da loja nova (fase 5 do SaaS). A maior parte dos passos se marca sozinha pelo que já
/// existe na loja; "loja" e "robo" o dono confirma; qualquer passo pode ficar para depois.
/// </summary>
public static class RegrasAssistente
{
    public const string Loja = "loja";
    public const string Produtos = "produtos";
    public const string WhatsApp = "whatsapp";
    public const string Pagamento = "pagamento";
    public const string Frete = "frete";
    public const string Robo = "robo";
    public const string Simulador = "simulador";

    public static readonly IReadOnlyList<string> Ordem = [Loja, Produtos, WhatsApp, Pagamento, Frete, Robo, Simulador];

    /// <summary>Passos que só ficam feitos quando o dono confirma.</summary>
    public static readonly IReadOnlySet<string> Confirmaveis = new HashSet<string> { Loja, Robo };

    /// <summary>Sem estes a loja não vende: o checklist só fecha com eles feitos.</summary>
    private static readonly IReadOnlySet<string> Obrigatorios = new HashSet<string> { Produtos, WhatsApp, Pagamento };

    public static bool Existe(string? passo) => passo is not null && Ordem.Contains(passo);

    public static string Titulo(string passo) => passo switch
    {
        Loja => "Dados da loja",
        Produtos => "Produtos e estoque",
        WhatsApp => "WhatsApp",
        Pagamento => "Pix e cartão",
        Frete => "Frete e entregas",
        Robo => "Robô de atendimento",
        Simulador => "Teste no simulador",
        _ => passo
    };

    public static IReadOnlyList<PassoAssistente> Passos(Loja loja, SituacaoDaLoja s) =>
        Ordem.Select(id =>
        {
            var disponivel = id != Frete || s.TemEntregas;
            var feito = id switch
            {
                Loja or Robo => loja.AssistenteConfirmados.Contains(id),
                Produtos => s.TemProdutoComSaldo,
                WhatsApp => s.WhatsAppConectado,
                Pagamento => s.PixPronto || s.CartaoConectado,
                Frete => s.FreteConfigurado,
                Simulador => s.TestouNoSimulador,
                _ => false
            };
            return new PassoAssistente(id, Titulo(id), feito, !feito && loja.AssistentePulados.Contains(id), disponivel, Obrigatorios.Contains(id));
        }).ToList();

    /// <summary>Pronta para vender: todos os obrigatórios feitos.</summary>
    public static bool ProntaParaVender(IEnumerable<PassoAssistente> passos) => passos.Where(p => p.Obrigatorio).All(p => p.Feito);

    /// <summary>Feitos ou pulados, contando só os que o plano tem.</summary>
    public static (int Resolvidos, int Total) Contagem(IEnumerable<PassoAssistente> passos)
    {
        var lista = passos.Where(p => p.Disponivel).ToList();
        return (lista.Count(p => p.Feito || p.Pulado), lista.Count);
    }

    /// <summary>Marca ou desmarca um passo numa lista (confirmados ou pulados), sem repetir.</summary>
    public static List<string> Alternar(List<string> lista, string passo, bool marcar)
    {
        var nova = lista.Where(p => p != passo && Existe(p)).ToList();
        if (marcar)
            nova.Add(passo);
        return nova;
    }
}
