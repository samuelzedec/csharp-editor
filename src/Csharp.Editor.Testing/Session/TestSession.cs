using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Testing;
using Csharp.Editor.Protocol.Dotnet;
using Csharp.Editor.Testing.Mtp;
using Csharp.Editor.Testing.Projects;
using Csharp.Editor.Testing.VSTest;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.Testing.Session;

/// <summary>O que a sessão está fazendo agora.</summary>
public enum TestSessionActivity
{
    Idle,
    Building,
    Discovering,
    Running,
}

/// <summary>Estado da sessão, com o progresso do build enquanto ele roda.</summary>
public sealed record TestSessionStatus(TestSessionActivity Activity, BuildProgress? Build = null);

/// <summary>
/// Os testes de uma solução: build, descoberta e execução com o runner de cada projeto (MTP ou VSTest).
/// Uma operação por vez; os eventos chegam em threads de fundo (a UI repassa para a UI thread) e os
/// resultados chegam em lote.
/// </summary>
public sealed partial class TestSession : ITestSession
{
    /// <summary>Código do erro quando já há uma operação em andamento.</summary>
    public const string BusyCode = "testing.busy";

    /// <summary>Código do erro quando um ou mais projetos não puderam ser descobertos ou executados.</summary>
    public const string ProjectFailedCode = "testing.project-failed";

    private const int MaxParallelProjects = 4;
    private static readonly TimeSpan DefaultBatchInterval = TimeSpan.FromMilliseconds(100);

    private readonly SolutionBuilder _builder;
    private readonly TestProjectLocator _locator;
    private readonly Dictionary<TestPlatform, ITestRunner> _runners;
    private readonly ILogger _logger;
    private readonly ResultBatcher _batcher;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _lock = new();

    private string? _solutionPath;
    private IReadOnlyList<string> _projectPaths = [];
    private IReadOnlyList<TestProject> _projects = [];
    private Dictionary<string, IReadOnlyList<DiscoveredTest>> _tests = new(StringComparer.Ordinal);
    private IReadOnlyList<TestNode> _trees = [];
    private readonly Dictionary<string, Error> _discoveryErrors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TestCaseResult> _results = new(StringComparer.Ordinal);
    private CancellationTokenSource? _current;

    public TestSession(ILoggerFactory? loggerFactory = null)
        : this(
            new SolutionBuilder(),
            new TestProjectLocator(loggerFactory?.CreateLogger<TestProjectLocator>()),
            [new MtpTestRunner(loggerFactory?.CreateLogger<MtpTestRunner>()), new VSTestTestRunner(loggerFactory?.CreateLogger<VSTestTestRunner>())],
            loggerFactory?.CreateLogger<TestSession>())
    {
    }

    internal TestSession(
        SolutionBuilder builder,
        TestProjectLocator locator,
        IEnumerable<ITestRunner> runners,
        ILogger? logger,
        TimeProvider? timeProvider = null,
        TimeSpan? batchInterval = null)
    {
        _builder = builder;
        _locator = locator;
        _runners = runners.ToDictionary(runner => runner.Platform);
        _logger = logger ?? NullLogger.Instance;
        _batcher = new ResultBatcher(batchInterval ?? DefaultBatchInterval, Deliver, timeProvider ?? TimeProvider.System);
    }

    /// <summary>Mudou o que a sessão está fazendo (ou o progresso do build).</summary>
    public event Action<TestSessionStatus>? StatusChanged;

    /// <summary>A árvore de testes mudou (descoberta nova).</summary>
    public event Action? TestsChanged;

    /// <summary>Lote de resultados novos, só o último de cada teste.</summary>
    public event Action<IReadOnlyList<TestCaseResult>>? ResultsReceived;

    /// <inheritdoc />
    public event Action<IReadOnlyList<Csharp.Editor.Core.Diagnostics.EditorDiagnostic>>? BuildFinished;

    /// <summary>Uma árvore por projeto de teste, na ordem da solução.</summary>
    public IReadOnlyList<TestNode> Trees
    {
        get
        {
            lock (_lock)
                return _trees;
        }
    }

    /// <summary>Projetos cuja descoberta falhou na última vez, com o motivo.</summary>
    public IReadOnlyList<Error> DiscoveryErrors
    {
        get
        {
            lock (_lock)
                return [.. _projects.Where(project => _discoveryErrors.ContainsKey(project.ProjectPath)).Select(project => _discoveryErrors[project.ProjectPath])];
        }
    }

    public bool IsBusy => _gate.CurrentCount == 0;

    /// <summary>O último resultado conhecido do teste, ou <see langword="null"/> se ele nunca rodou.</summary>
    public TestCaseResult? ResultOf(string testId)
    {
        lock (_lock)
            return _results.GetValueOrDefault(testId);
    }

    /// <summary>
    /// Compila e descobre os testes: da solução (<paramref name="solutionPath"/>) ou, sem solução, dos
    /// projetos de <paramref name="projectPaths"/>. Falha de descoberta de um projeto não derruba os
    /// outros: fica em <see cref="DiscoveryErrors"/>.
    /// </summary>
    public Task<Result> LoadAsync(string? solutionPath, IReadOnlyList<string> projectPaths, CancellationToken cancellationToken) =>
        ExclusiveAsync(async token =>
        {
            _solutionPath = solutionPath;
            _projectPaths = projectPaths;
            var build = await BuildAsync(token).ConfigureAwait(false);
            if (build.IsFailure)
                return build;

            Report(new TestSessionStatus(TestSessionActivity.Discovering));
            IReadOnlyList<TestProject> projects;
            if (solutionPath is not null)
            {
                var found = await _locator.FindInSolutionAsync(solutionPath, token).ConfigureAwait(false);
                if (found.IsFailure)
                    return found.Error;

                projects = found.Value;
            }
            else
            {
                projects = await _locator.FindAsync(projectPaths, token).ConfigureAwait(false);
            }

            lock (_lock)
            {
                _projects = projects;
                _tests = new(StringComparer.Ordinal);
                _discoveryErrors.Clear();
                _results.Clear();
            }

            await DiscoverAsync(projects, token).ConfigureAwait(false);
            return Result.Success();
        }, cancellationToken);

    public Task<Result> RunAllAsync(CancellationToken cancellationToken) => RunCoreAsync(null, cancellationToken);

    /// <summary>Executa os testes pedidos (uma seleção ou um só).</summary>
    public Task<Result> RunAsync(IReadOnlyList<string> testIds, CancellationToken cancellationToken) => RunCoreAsync(testIds, cancellationToken);

    /// <summary>
    /// Depura os testes pedidos: o processo de teste é iniciado por <paramref name="debugger"/>. Um projeto
    /// por vez: com testes de vários projetos, só o primeiro na ordem da solução roda.
    /// </summary>
    public Task<Result> DebugAsync(IReadOnlyList<string> testIds, ITestHostLauncher debugger, CancellationToken cancellationToken) =>
        RunCoreAsync(testIds, cancellationToken, debugger);

    /// <summary>Executa os testes cujo último resultado foi falha.</summary>
    public Task<Result> RunFailedAsync(CancellationToken cancellationToken)
    {
        List<string> failed;
        lock (_lock)
            failed = [.. _results.Values.Where(result => result.Outcome == TestOutcome.Failed).Select(result => result.TestId)];

        return RunCoreAsync(failed, cancellationToken);
    }

    /// <summary>Cancela a operação em andamento, se houver.</summary>
    public void Cancel()
    {
        lock (_lock)
            _current?.Cancel();
    }

    public void Dispose()
    {
        _batcher.Dispose();
        _gate.Dispose();
    }

    private Task<Result> RunCoreAsync(IReadOnlyList<string>? testIds, CancellationToken cancellationToken, ITestHostLauncher? debugger = null) =>
        ExclusiveAsync(async token =>
        {
            HashSet<string>? wanted = testIds is null ? null : new(testIds, StringComparer.Ordinal);
            IReadOnlyList<TestProject> projects;
            lock (_lock)
            {
                if (_projects.Count == 0)
                    return Error.Validation("Nenhum projeto de teste carregado.", ProjectFailedCode);

                projects = wanted is null
                    ? _projects
                    : [.. _projects.Where(project => _tests.GetValueOrDefault(project.ProjectPath)?.Any(test => wanted.Contains(test.Id)) == true)];
            }

            if (projects.Count == 0)
                return Result.Success();

            var build = await BuildAsync(token).ConfigureAwait(false);
            if (build.IsFailure)
                return build;

            // O build pode ter mudado os testes: descobre de novo os projetos que vão rodar.
            await DiscoverAsync(projects, token).ConfigureAwait(false);

            List<(TestProject Project, IReadOnlyList<DiscoveredTest> Tests, bool All)> plan = [];
            lock (_lock)
            {
                foreach (var project in projects)
                {
                    var tests = _tests.GetValueOrDefault(project.ProjectPath) ?? [];
                    var selected = wanted is null ? tests : [.. tests.Where(test => wanted.Contains(test.Id))];
                    if (selected.Count > 0)
                        plan.Add((project, selected, wanted is null));
                }
            }

            if (debugger is not null && plan.Count > 1)
                plan.RemoveRange(1, plan.Count - 1);

            // Tudo que vai rodar começa como não executado: o que não receber resultado fica assim.
            foreach (var (_, tests, _) in plan)
            {
                foreach (var test in tests)
                    _batcher.Add(new TestCaseResult(test.Id, TestOutcome.NotRun));
            }

            Report(new TestSessionStatus(TestSessionActivity.Running));
            List<string> failures = [];
            try
            {
                await Parallel.ForEachAsync(
                    plan,
                    new ParallelOptions { MaxDegreeOfParallelism = MaxParallelProjects, CancellationToken = token },
                    async (item, itemToken) =>
                    {
                        var runner = _runners[item.Project.Platform];
                        var result = await runner.RunAsync(item.Project, item.All ? null : item.Tests, _batcher.Add, itemToken, debugger).ConfigureAwait(false);
                        if (result.IsFailure)
                        {
                            LogRunFailed(_logger, item.Project.Name, result.Error.Message);
                            lock (failures)
                                failures.Add($"{item.Project.Name}: {result.Error.Message}");
                        }
                    }).ConfigureAwait(false);
            }
            finally
            {
                _batcher.Flush();
                FinishRunning(token.IsCancellationRequested ? TestOutcome.Cancelled : TestOutcome.NotRun);
            }

            return failures.Count == 0 ? Result.Success() : Error.Failure(string.Join('\n', failures), ProjectFailedCode);
        }, cancellationToken);

    private async Task<Result> ExclusiveAsync(Func<CancellationToken, Task<Result>> operation, CancellationToken cancellationToken)
    {
        if (!await _gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            return Error.Conflict("Já existe uma operação de testes em andamento.", BusyCode);

        using var current = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_lock)
            _current = current;

        try
        {
            return await operation(current.Token).ConfigureAwait(false);
        }
        finally
        {
            lock (_lock)
                _current = null;

            Report(new TestSessionStatus(TestSessionActivity.Idle));
            _gate.Release();
        }
    }

    private async Task<Result> BuildAsync(CancellationToken cancellationToken)
    {
        Report(new TestSessionStatus(TestSessionActivity.Building, new BuildProgress(0, null)));
        IReadOnlyList<string> targets = _solutionPath is not null ? [_solutionPath] : _projectPaths;
        var completed = 0;
        List<Csharp.Editor.Core.Diagnostics.EditorDiagnostic> diagnostics = [];
        try
        {
            foreach (var target in targets)
            {
                var offset = completed;
                var last = 0;
                var report = await _builder.BuildAsync(
                    target,
                    progress =>
                    {
                        last = progress.CompletedProjects;
                        Report(new TestSessionStatus(TestSessionActivity.Building, progress with { CompletedProjects = offset + progress.CompletedProjects }));
                    },
                    cancellationToken).ConfigureAwait(false);
                diagnostics.AddRange(report.Diagnostics);
                if (report.IsFailure)
                    return report.Result;

                completed += last;
            }

            return Result.Success();
        }
        finally
        {
            if (!cancellationToken.IsCancellationRequested)
                BuildFinished?.Invoke(diagnostics);
        }
    }

    private async Task DiscoverAsync(IReadOnlyList<TestProject> projects, CancellationToken cancellationToken)
    {
        Report(new TestSessionStatus(TestSessionActivity.Discovering));
        var discovered = new (TestProject Project, Result<IReadOnlyList<DiscoveredTest>> Result)[projects.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, projects.Count),
            new ParallelOptions { MaxDegreeOfParallelism = MaxParallelProjects, CancellationToken = cancellationToken },
            async (index, token) =>
            {
                var project = projects[index];
                discovered[index] = (project, await _runners[project.Platform].DiscoverAsync(project, token).ConfigureAwait(false));
            }).ConfigureAwait(false);

        lock (_lock)
        {
            foreach (var (project, result) in discovered)
            {
                if (result.IsSuccess)
                {
                    _tests[project.ProjectPath] = result.Value;
                    _discoveryErrors.Remove(project.ProjectPath);
                    continue;
                }

                LogDiscoveryFailed(_logger, project.Name, result.Error.Message);
                _tests[project.ProjectPath] = [];
                _discoveryErrors[project.ProjectPath] = Error.Failure($"{project.Name}: {result.Error.Message}", result.Error.Code);
            }

            _trees = [.. _projects.Select(project => TestTree.Build(project, _tests.GetValueOrDefault(project.ProjectPath) ?? []))];
        }

        TestsChanged?.Invoke();
    }

    /// <summary>Teste que ficou em execução quando a execução acabou (cancelada ou não) ganha um desfecho.</summary>
    private void FinishRunning(TestOutcome outcome)
    {
        List<TestCaseResult> unfinished;
        lock (_lock)
            unfinished = [.. _results.Values.Where(result => result.Outcome == TestOutcome.Running)];

        foreach (var result in unfinished)
            _batcher.Add(result with { Outcome = outcome });

        _batcher.Flush();
    }

    private void Deliver(IReadOnlyList<TestCaseResult> batch)
    {
        lock (_lock)
        {
            foreach (var result in batch)
                _results[result.TestId] = result;
        }

        ResultsReceived?.Invoke(batch);
    }

    private void Report(TestSessionStatus status) => StatusChanged?.Invoke(status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A descoberta de testes de {Project} falhou: {Reason}")]
    private static partial void LogDiscoveryFailed(ILogger logger, string project, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A execução de testes de {Project} falhou: {Reason}")]
    private static partial void LogRunFailed(ILogger logger, string project, string reason);
}