namespace Calc;

public static class Calculadora
{
    public static int Somar(int a, int b) => a + b;

    // Erro proposital: os testes "Falha" de cada framework dependem dele (ver EXPECTED.md).
    public static int Multiplicar(int a, int b) => a + b;
}
