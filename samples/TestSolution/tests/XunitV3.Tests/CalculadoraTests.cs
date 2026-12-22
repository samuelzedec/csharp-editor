using Xunit;

namespace Calc.XunitV3Tests;

public sealed class CalculadoraTests
{
    [Fact]
    public void Somar_DoisNumeros_Passa() => Assert.Equal(5, Calculadora.Somar(2, 3));

    [Fact]
    public void Multiplicar_DoisNumeros_Falha() => Assert.Equal(6, Calculadora.Multiplicar(2, 3));

    [Fact(Skip = "Ignorado de propósito")]
    public void Ignorado() => Assert.Equal(0, Calculadora.Somar(0, 0));

    [Theory]
    [InlineData(1, 1, 2)]
    [InlineData(2, 2, 4)]
    public void Somar_Casos_Passa(int a, int b, int esperado) => Assert.Equal(esperado, Calculadora.Somar(a, b));

    [Fact]
    public void Saida_EscreveTexto_Passa()
    {
        TestContext.Current.TestOutputHelper?.WriteLine("saída do teste");
        Assert.Equal(2, Calculadora.Somar(1, 1));
    }

    [Fact]
    public async Task Lento_DezSegundos_Passa() => await Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
}
