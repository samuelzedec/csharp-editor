using NUnit.Framework;

namespace Calc.NUnitTests;

public sealed class CalculadoraTests
{
    [Test]
    public void Somar_DoisNumeros_Passa() => Assert.That(Calculadora.Somar(2, 3), Is.EqualTo(5));

    [Test]
    public void Multiplicar_DoisNumeros_Falha() => Assert.That(Calculadora.Multiplicar(2, 3), Is.EqualTo(6));

    [Test]
    [Ignore("Ignorado de propósito")]
    public void Ignorado() => Assert.That(Calculadora.Somar(0, 0), Is.EqualTo(0));

    [TestCase(1, 1, 2)]
    [TestCase(2, 2, 4)]
    public void Somar_Casos_Passa(int a, int b, int esperado) => Assert.That(Calculadora.Somar(a, b), Is.EqualTo(esperado));

    [Test]
    public void Saida_EscreveTexto_Passa()
    {
        TestContext.Out.WriteLine("saída do teste");
        Assert.That(Calculadora.Somar(1, 1), Is.EqualTo(2));
    }

    [Test]
    public async Task Lento_DezSegundos_Passa() => await Task.Delay(TimeSpan.FromSeconds(10), TestContext.CurrentContext.CancellationToken);
}
