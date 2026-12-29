using System.Collections.Concurrent;
using System.Text.Json;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Testing;
using Csharp.Editor.Protocol.Dotnet;
using Csharp.Editor.Testing.Projects;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.Testing.VSTest;

/// <summary>
/// Runner pelo modo de design do <c>vstest.console</c> do SDK do projeto (ADR-0017). O caminho do
/// console vem da avaliação do MSBuild (<c>VSTestConsolePath</c>), porque cada <c>global.json</c> pode
/// fixar um SDK diferente.
/// </summary>
public sealed partial class VSTestTestRunner : ITestRunner
{
    private const string RunSettings = "<RunSettings><RunConfiguration><DesignMode>true</DesignMode></RunConfiguration></RunSettings>";
    private static readonly TimeSpan AbortTimeout = TimeSpan.FromSeconds(10);

    private readonly IDotnetCli _cli;
    private readonly ILogger _logger;
    private readonly Func<string, string, ILogger, CancellationToken, Task<Result<VSTestSession>>> _startSession;
    private readonly ConcurrentDictionary<string, string> _consolePaths = new(StringComparer.Ordinal);

    // A execução de um subconjunto manda de volta os TestCase completos que a descoberta devolveu.
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, JsonElement>> _discovered = new(StringComparer.Ordinal);

    public VSTestTestRunner(ILogger<VSTestTestRunner>? logger = null)
        : this(new DotnetCli(), VSTestSession.StartAsync, logger)
    {
    }

    internal VSTestTestRunner(IDotnetCli cli, Func<string, string, ILogger, CancellationToken, Task<Result<VSTestSession>>> startSession, ILogger<VSTestTestRunner>? logger = null)
    {
        _cli = cli;
        _startSession = startSession;
        _logger = logger ?? NullLogger<VSTestTestRunner>.Instance;
    }

    public TestPlatform Platform => TestPlatform.VSTest;

    public async Task<Result<IReadOnlyList<DiscoveredTest>>> DiscoverAsync(TestProject project, CancellationToken cancellationToken)
    {
        var started = await StartAsync(project, cancellationToken).ConfigureAwait(false);
        if (started.IsFailure)
            return started.Error;

        await using var session = started.Value;
        var discovered = await DiscoverCoreAsync(session, project, cancellationToken).ConfigureAwait(false);
        if (discovered.IsFailure)
            return discovered.Error;

        _discovered[project.ProjectPath] = discovered.Value.ToDictionary(pair => pair.Test.Id, pair => pair.TestCase, StringComparer.Ordinal);
        return discovered.Value.Select(pair => pair.Test).ToList();
    }

    /// <summary>
    /// Executa pelo <c>vstest.console</c>. Depurar não dá: ele sempre inicia o test host sozinho e pede para a
    /// IDE anexar (<c>EditorAttachDebugger</c>), e o SharpDbg não anexa a processo já rodando.
    /// </summary>
    public async Task<Result> RunAsync(TestProject project, IReadOnlyList<DiscoveredTest>? tests, Action<TestCaseResult> onResult, CancellationToken cancellationToken, ITestHostLauncher? debugger = null)
    {
        if (debugger is not null)
            return Error.Unavailable($"Depurar testes VSTest ainda não funciona ({project.Name}): o debugger não anexa ao test host que o vstest inicia. Testes MTP (xUnit v3) podem ser depurados.", TestingCodes.DebugUnsupported);

        var started = await StartAsync(project, cancellationToken).ConfigureAwait(false);
        if (started.IsFailure)
            return started.Error;

        await using var session = started.Value;
        VSTestRunPayload payload;
        if (tests is null)
        {
            payload = new VSTestRunPayload { Sources = [project.TargetPath], RunSettings = RunSettings };
        }
        else
        {
            var testCases = await TestCasesAsync(session, project, tests, cancellationToken).ConfigureAwait(false);
            if (testCases.IsFailure)
                return testCases.Error;

            if (testCases.Value.Count == 0)
                return Result.Success();

            payload = new VSTestRunPayload { TestCases = testCases.Value, RunSettings = RunSettings };
        }

        await session.SendAsync(VSTestMessageTypes.RunAllWithDefaultHost, payload, VSTestJsonContext.Default.VSTestRunPayload, cancellationToken).ConfigureAwait(false);
        return await ReceiveResultsAsync(session, onResult, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result<VSTestSession>> StartAsync(TestProject project, CancellationToken cancellationToken)
    {
        if (!_consolePaths.TryGetValue(project.ProjectPath, out var consolePath))
        {
            var properties = await MsBuildProperties.QueryAsync(_cli, project.ProjectPath, ["VSTestConsolePath"], null, cancellationToken).ConfigureAwait(false);
            if (properties.IsFailure)
                return properties.Error;

            consolePath = properties.Value.Value("VSTestConsolePath");
            if (consolePath.Length == 0)
                return Error.Unavailable($"O SDK de {project.Name} não informa o VSTestConsolePath.", TestingCodes.ProcessFailed);

            _consolePaths[project.ProjectPath] = consolePath;
        }

        return await _startSession(consolePath, Path.GetDirectoryName(project.TargetPath)!, _logger, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result<List<(DiscoveredTest Test, JsonElement TestCase)>>> DiscoverCoreAsync(VSTestSession session, TestProject project, CancellationToken cancellationToken)
    {
        await session.SendAsync(
            VSTestMessageTypes.DiscoveryStart,
            new VSTestDiscoveryPayload { Sources = [project.TargetPath], RunSettings = RunSettings },
            VSTestJsonContext.Default.VSTestDiscoveryPayload,
            cancellationToken).ConfigureAwait(false);

        List<(DiscoveredTest, JsonElement)> found = [];
        void Add(JsonElement testCases)
        {
            if (testCases.ValueKind != JsonValueKind.Array)
                return;

            foreach (var testCase in testCases.EnumerateArray())
            {
                if (VSTestCaseMapper.ToDiscovered(testCase, project.ProjectPath) is { } test)
                    found.Add((test, testCase));
            }
        }

        while (true)
        {
            var message = await session.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            switch (message)
            {
                case null:
                    return ConnectionClosed();
                case { MessageType: VSTestMessageTypes.TestFound }:
                    Add(message.Payload);
                    break;
                case { MessageType: VSTestMessageTypes.DiscoveryCompleted }:
                    if (message.Payload.ValueKind == JsonValueKind.Object && message.Payload.TryGetProperty("LastDiscoveredTests", out var last))
                        Add(last);

                    if (message.Payload.ValueKind == JsonValueKind.Object && message.Payload.TryGetProperty("IsAborted", out var aborted) && aborted.ValueKind == JsonValueKind.True)
                        return Error.Failure($"A descoberta de {project.Name} foi interrompida pelo vstest.", TestingCodes.ProtocolFailed);

                    return found;
            }
        }
    }

    private async Task<Result<List<JsonElement>>> TestCasesAsync(VSTestSession session, TestProject project, IReadOnlyList<DiscoveredTest> tests, CancellationToken cancellationToken)
    {
        if (!_discovered.TryGetValue(project.ProjectPath, out var known) || tests.Any(test => !known.ContainsKey(test.Id)))
        {
            // Pedido de testes de uma descoberta que este runner não fez: descobre de novo na mesma sessão.
            var discovered = await DiscoverCoreAsync(session, project, cancellationToken).ConfigureAwait(false);
            if (discovered.IsFailure)
                return discovered.Error;

            known = discovered.Value.ToDictionary(pair => pair.Test.Id, pair => pair.TestCase, StringComparer.Ordinal);
            _discovered[project.ProjectPath] = known;
        }

        List<JsonElement> testCases = [];
        foreach (var test in tests)
        {
            if (known.TryGetValue(test.Id, out var testCase))
                testCases.Add(testCase);
            else
                LogUnknownTest(_logger, test.Id, project.Name);
        }

        return testCases;
    }

    private async Task<Result> ReceiveResultsAsync(VSTestSession session, Action<TestCaseResult> onResult, CancellationToken cancellationToken)
    {
        // O cancelamento vira Abort, que derruba o test host sem esperar o teste em andamento; a
        // leitura segue até o vstest confirmar, com limite de tempo.
        using var reading = new CancellationTokenSource();
        await using var registration = cancellationToken.Register(() =>
        {
            _ = AbortAsync(session);
            reading.CancelAfter(AbortTimeout);
        }).ConfigureAwait(false);

        HashSet<string> running = new(StringComparer.Ordinal);
        void Deliver(JsonElement statistics)
        {
            if (statistics.ValueKind != JsonValueKind.Object)
                return;

            if (statistics.TryGetProperty("NewTestResults", out var results) && results.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in results.EnumerateArray())
                {
                    if (VSTestCaseMapper.ToResult(item) is { } result)
                        onResult(result);
                }
            }

            if (statistics.TryGetProperty("ActiveTests", out var active) && active.ValueKind == JsonValueKind.Array)
            {
                foreach (var testCase in active.EnumerateArray())
                {
                    if (VSTestCaseMapper.IdOf(testCase) is { } id && running.Add(id))
                        onResult(new TestCaseResult(id, TestOutcome.Running));
                }
            }
        }

        try
        {
            while (true)
            {
                var message = await session.ReceiveAsync(reading.Token).ConfigureAwait(false);
                switch (message)
                {
                    case null:
                        cancellationToken.ThrowIfCancellationRequested();
                        return ConnectionClosed();
                    case { MessageType: VSTestMessageTypes.StatsChange }:
                        Deliver(message.Payload);
                        break;
                    case { MessageType: VSTestMessageTypes.ExecutionCompleted }:
                        if (message.Payload.ValueKind == JsonValueKind.Object && message.Payload.TryGetProperty("LastRunTests", out var last))
                            Deliver(last);

                        cancellationToken.ThrowIfCancellationRequested();
                        return RunError(message.Payload) is { } error ? Error.Failure(error, TestingCodes.ProtocolFailed) : Result.Success();
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
    }

    private async Task AbortAsync(VSTestSession session)
    {
        try
        {
            await session.SendAsync(VSTestMessageTypes.Abort, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
            LogAbortFailed(_logger, exception.Message);
        }
    }

    private static string? RunError(JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object
            || !payload.TryGetProperty("TestRunCompleteArgs", out var complete)
            || complete.ValueKind != JsonValueKind.Object
            || !complete.TryGetProperty("Error", out var error)
            || error.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return error.ValueKind == JsonValueKind.Object && error.TryGetProperty("Message", out var message) && message.GetString() is { } text
            ? $"O vstest falhou: {text}"
            : $"O vstest falhou: {error.GetRawText()}";
    }

    private static Error ConnectionClosed() => Error.Unavailable("O vstest.console fechou a conexão no meio do pedido.", TestingCodes.ProcessFailed);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Teste {TestId} não existe mais em {Project}; ficou fora da execução")]
    private static partial void LogUnknownTest(ILogger logger, string testId, string project);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Não foi possível pedir o Abort ao vstest.console: {Reason}")]
    private static partial void LogAbortFailed(ILogger logger, string reason);
}