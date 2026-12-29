namespace Csharp.Editor.Testing;

/// <summary>Códigos de <see cref="Csharp.Editor.Core.Common.Error"/> do runner de testes.</summary>
public static class TestingCodes
{
    /// <summary>O processo de teste (ou o <c>vstest.console</c>) não iniciou ou não conectou.</summary>
    public const string ProcessFailed = "testing.process-failed";

    /// <summary>O processo respondeu fora do protocolo esperado.</summary>
    public const string ProtocolFailed = "testing.protocol-failed";

    /// <summary>
    /// Depurar teste VSTest: o <c>vstest.console</c> inicia o test host e pede para anexar, e o SharpDbg não
    /// anexa a processo já rodando.
    /// </summary>
    public const string DebugUnsupported = "testing.debug-unsupported";
}