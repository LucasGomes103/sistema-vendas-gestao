using SistemaVendas.Infrastructure.Dados;

namespace SistemaVendas.Api.Tests;

/// <summary>O login de demonstração (README) nunca cria a primeira loja em produção.</summary>
public class LoginDemonstracaoTests
{
    [Theory]
    [InlineData("dono@demo.local", "SenhaForte#2026", true)]
    [InlineData(" DONO@Demo.Local ", null, true)]
    [InlineData("lucas@lagchat.com.br", "Demo@123", true)]
    [InlineData("lucas@lagchat.com.br", "SenhaForte#2026", false)]
    [InlineData("demo.local@gmail.com", null, false)]
    [InlineData(null, null, false)]
    public void Reconhece_login_de_demonstracao(string? email, string? senha, bool esperado) =>
        Assert.Equal(esperado, PrimeiraLoja.EhLoginDeDemonstracao(email, senha));
}
