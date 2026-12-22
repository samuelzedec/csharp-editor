using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Calc.MSTestTests;

[TestClass]
public sealed class CalculadoraTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void Somar_DoisNumeros_Passa() => Assert.AreEqual(5, Calculadora.Somar(2, 3));

    [TestMethod]
    public void Multiplicar_DoisNumeros_Falha() => Assert.AreEqual(6, Calculadora.Multiplicar(2, 3));

    [TestMethod]
    [Ignore("Ignorado de propósito")]
    public void Ignorado() => Assert.AreEqual(0, Calculadora.Somar(0, 0));

    [TestMethod]
    [DataRow(1, 1, 2)]
    [DataRow(2, 2, 4)]
    public void Somar_Casos_Passa(int a, int b, int esperado) => Assert.AreEqual(esperado, Calculadora.Somar(a, b));

    [TestMethod]
    public void Saida_EscreveTexto_Passa()
    {
        TestContext.WriteLine("saída do teste");
        Assert.AreEqual(2, Calculadora.Somar(1, 1));
    }

    [TestMethod]
    public async Task Lento_DezSegundos_Passa() => await Task.Delay(TimeSpan.FromSeconds(10), TestContext.CancellationToken);
}
