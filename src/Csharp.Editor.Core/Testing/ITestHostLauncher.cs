using Csharp.Editor.Core.Common;

namespace Csharp.Editor.Core.Testing;

/// <summary>Processo de teste a iniciar: executável, argumentos, pasta e variáveis de ambiente extras.</summary>
public sealed record TestHostStart(
    string FileName,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    IReadOnlyDictionary<string, string> Environment);

/// <summary>
/// Quem inicia o processo de teste quando ele é depurado (Fase 1E, E3): o debugger precisa abrir o
/// processo, porque o SharpDbg não anexa a um processo já rodando. Devolve o pid.
/// </summary>
public interface ITestHostLauncher
{
    Task<Result<int>> StartAsync(TestHostStart start, CancellationToken cancellationToken);
}