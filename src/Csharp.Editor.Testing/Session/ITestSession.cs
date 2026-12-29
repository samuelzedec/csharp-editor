using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Testing;

namespace Csharp.Editor.Testing.Session;

/// <summary>Contrato da <see cref="TestSession"/> para quem a usa (o painel Testes da App).</summary>
public interface ITestSession : IDisposable
{
    /// <summary>Mudou o que a sessão está fazendo (ou o progresso do build). Chega em thread de fundo.</summary>
    event Action<TestSessionStatus>? StatusChanged;

    /// <summary>A árvore de testes mudou (descoberta nova). Chega em thread de fundo.</summary>
    event Action? TestsChanged;

    /// <summary>Lote de resultados novos, só o último de cada teste. Chega em thread de fundo.</summary>
    event Action<IReadOnlyList<TestCaseResult>>? ResultsReceived;

    /// <summary>
    /// O build que vem antes de descobrir ou executar terminou (com ou sem erro, não cancelado): erros e
    /// avisos da saída, para a fonte "Build" do painel Problemas. Chega em thread de fundo.
    /// </summary>
    event Action<IReadOnlyList<Csharp.Editor.Core.Diagnostics.EditorDiagnostic>>? BuildFinished;

    /// <summary>Uma árvore por projeto de teste, na ordem da solução.</summary>
    IReadOnlyList<TestNode> Trees { get; }

    /// <summary>Projetos cuja descoberta falhou na última vez, com o motivo.</summary>
    IReadOnlyList<Error> DiscoveryErrors { get; }

    bool IsBusy { get; }

    /// <summary>Compila e descobre os testes da solução ou, sem solução, dos projetos.</summary>
    Task<Result> LoadAsync(string? solutionPath, IReadOnlyList<string> projectPaths, CancellationToken cancellationToken);

    Task<Result> RunAllAsync(CancellationToken cancellationToken);

    /// <summary>Executa os testes pedidos (uma seleção ou um só).</summary>
    Task<Result> RunAsync(IReadOnlyList<string> testIds, CancellationToken cancellationToken);

    /// <summary>Depura os testes pedidos de um projeto: o processo de teste é iniciado pelo debugger.</summary>
    Task<Result> DebugAsync(IReadOnlyList<string> testIds, ITestHostLauncher debugger, CancellationToken cancellationToken);

    /// <summary>Executa os testes cujo último resultado foi falha.</summary>
    Task<Result> RunFailedAsync(CancellationToken cancellationToken);

    /// <summary>Cancela a operação em andamento, se houver.</summary>
    void Cancel();
}