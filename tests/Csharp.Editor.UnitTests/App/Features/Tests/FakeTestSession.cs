using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Testing;
using Csharp.Editor.Testing.Session;

namespace Csharp.Editor.UnitTests.App.Features.Tests;

/// <summary>
/// Sessão de testes de mentira: carregar publica <see cref="Discovered"/>; executar publica o resultado
/// de <see cref="Outcomes"/> para cada teste pedido. <see cref="Gate"/> segura a operação.
/// </summary>
internal sealed class FakeTestSession : ITestSession
{
    public const string ProjectPath = "/work/Sample.Tests/Sample.Tests.csproj";

    private IReadOnlyList<TestNode> _trees = [];

    public event Action<TestSessionStatus>? StatusChanged;
    public event Action? TestsChanged;
    public event Action<IReadOnlyList<TestCaseResult>>? ResultsReceived;
    public event Action<IReadOnlyList<Csharp.Editor.Core.Diagnostics.EditorDiagnostic>>? BuildFinished;

    public List<DiscoveredTest> Discovered { get; } = [];
    public Dictionary<string, TestCaseResult> Outcomes { get; } = new(StringComparer.Ordinal);
    public List<string> Calls { get; } = [];
    public List<IReadOnlyList<string>?> RunRequests { get; } = [];
    public Result LoadResult { get; set; } = Result.Success();
    public IReadOnlyList<Error> Errors { get; set; } = [];

    /// <summary>Quando preenchido, cada operação espera por ele antes de terminar.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public int CancelCount { get; private set; }

    public IReadOnlyList<TestNode> Trees => _trees;
    public IReadOnlyList<Error> DiscoveryErrors => Errors;
    public bool IsBusy { get; private set; }

    public static DiscoveredTest Test(string className, string method, string? caseName = null, string? @namespace = "Sample.Tests", params TestTrait[] traits) =>
        new(
            $"{className}.{method}{caseName}",
            ProjectPath,
            $"{@namespace}.{className}.{method}",
            caseName is null ? method : $"{method}{caseName}",
            @namespace ?? string.Empty,
            className,
            method,
            caseName,
            new TestLocation($"/work/Sample.Tests/{className}.cs", 10),
            traits);

    public async Task<Result> LoadAsync(string? solutionPath, IReadOnlyList<string> projectPaths, CancellationToken cancellationToken)
    {
        Calls.Add($"load:{solutionPath}");
        return await OperateAsync(() =>
        {
            if (LoadResult.IsFailure)
                return LoadResult;

            _trees = [TestTree.Build(new TestProject(ProjectPath, "Sample.Tests", "/work/out/Sample.Tests.dll", TestPlatform.TestingPlatform), [.. Discovered])];
            TestsChanged?.Invoke();
            return Result.Success();
        });
    }

    public Task<Result> RunAllAsync(CancellationToken cancellationToken)
    {
        Calls.Add("runAll");
        return RunCoreAsync(null);
    }

    public Task<Result> RunAsync(IReadOnlyList<string> testIds, CancellationToken cancellationToken)
    {
        Calls.Add("run");
        return RunCoreAsync(testIds);
    }

    /// <summary>Último launcher recebido para depurar.</summary>
    public ITestHostLauncher? Debugger { get; private set; }

    public Task<Result> DebugAsync(IReadOnlyList<string> testIds, ITestHostLauncher debugger, CancellationToken cancellationToken)
    {
        Calls.Add("debug");
        Debugger = debugger;
        return RunCoreAsync(testIds);
    }

    public Task<Result> RunFailedAsync(CancellationToken cancellationToken)
    {
        Calls.Add("runFailed");
        return RunCoreAsync(null);
    }

    public void Cancel()
    {
        CancelCount++;
        Gate?.TrySetCanceled();
    }

    public void Dispose()
    {
    }

    public void RaiseStatus(TestSessionStatus status) => StatusChanged?.Invoke(status);

    public void RaiseBuildFinished(IReadOnlyList<Csharp.Editor.Core.Diagnostics.EditorDiagnostic> diagnostics) => BuildFinished?.Invoke(diagnostics);

    private Task<Result> RunCoreAsync(IReadOnlyList<string>? ids)
    {
        RunRequests.Add(ids);
        return OperateAsync(() =>
        {
            var wanted = ids ?? [.. Discovered.Select(test => test.Id)];
            ResultsReceived?.Invoke([.. wanted.Select(id => Outcomes.GetValueOrDefault(id) ?? new TestCaseResult(id, TestOutcome.Passed, TimeSpan.FromMilliseconds(10)))]);
            return Result.Success();
        });
    }

    private async Task<Result> OperateAsync(Func<Result> body)
    {
        IsBusy = true;
        StatusChanged?.Invoke(new TestSessionStatus(TestSessionActivity.Running));
        try
        {
            if (Gate is { } gate)
                await gate.Task;

            return body();
        }
        finally
        {
            IsBusy = false;
            StatusChanged?.Invoke(new TestSessionStatus(TestSessionActivity.Idle));
        }
    }
}