using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Testing;

namespace Csharp.Editor.UnitTests.Testing;

/// <summary>Runner falso: descobre a lista dada e executa com o roteiro que o teste definir.</summary>
internal sealed class FakeTestRunner(TestPlatform platform) : ITestRunner
{
    public TestPlatform Platform => platform;

    public Func<TestProject, Result<IReadOnlyList<DiscoveredTest>>> Discover { get; set; } = _ => Result<IReadOnlyList<DiscoveredTest>>.Success([]);

    public Func<TestProject, IReadOnlyList<DiscoveredTest>?, Action<TestCaseResult>, CancellationToken, Task<Result>> Run { get; set; } =
        (_, _, _, _) => Task.FromResult(Result.Success());

    public List<(TestProject Project, IReadOnlyList<DiscoveredTest>? Tests)> Runs { get; } = [];

    /// <summary>Launcher recebido em cada execução, na ordem (nulo quando não é para depurar).</summary>
    public List<ITestHostLauncher?> Debuggers { get; } = [];

    public Task<Result<IReadOnlyList<DiscoveredTest>>> DiscoverAsync(TestProject project, CancellationToken cancellationToken) =>
        Task.FromResult(Discover(project));

    public Task<Result> RunAsync(TestProject project, IReadOnlyList<DiscoveredTest>? tests, Action<TestCaseResult> onResult, CancellationToken cancellationToken, ITestHostLauncher? debugger = null)
    {
        lock (Runs)
        {
            Runs.Add((project, tests));
            Debuggers.Add(debugger);
        }

        return Run(project, tests, onResult, cancellationToken);
    }

    public static DiscoveredTest Test(string id, string projectPath, string method = "Metodo") =>
        new(id, projectPath, $"N.Classe.{method}", method, "N", "Classe", method, null, null, []);
}