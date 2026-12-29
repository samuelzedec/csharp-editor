using Csharp.Editor.Core.Common;

namespace Csharp.Editor.Core.Testing;

/// <summary>
/// Descobre e executa os testes de um projeto já compilado, por uma plataforma (MTP ou VSTest).
/// Cancelamento propaga como <see cref="OperationCanceledException"/>.
/// </summary>
public interface ITestRunner
{
    TestPlatform Platform { get; }

    Task<Result<IReadOnlyList<DiscoveredTest>>> DiscoverAsync(TestProject project, CancellationToken cancellationToken);

    /// <summary>
    /// Executa <paramref name="tests"/> (todos do projeto, se <see langword="null"/>). Cada mudança de
    /// estado chega por <paramref name="onResult"/>, fora da UI thread. Com <paramref name="debugger"/>, o
    /// processo de teste é iniciado por ele, para ser depurado.
    /// </summary>
    Task<Result> RunAsync(
        TestProject project,
        IReadOnlyList<DiscoveredTest>? tests,
        Action<TestCaseResult> onResult,
        CancellationToken cancellationToken,
        ITestHostLauncher? debugger = null);
}