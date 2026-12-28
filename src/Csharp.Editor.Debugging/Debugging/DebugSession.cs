using System.Text.Json;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Debugging.Adapter;
using Csharp.Editor.Debugging.Dap;
using Csharp.Editor.Protocol.Dotnet;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.Debugging.Debugging;

/// <summary>
/// Uma sessão de depuração sobre DAP (ADR-0025). Segue o protocolo e não a ordem de um adaptador:
/// o <c>initialized</c> pode chegar antes ou depois do <c>launch</c>, e os breakpoints só são mandados
/// depois dele. Os eventos saem na thread de leitura; quem desenha passa para a UI thread.
/// </summary>
public sealed partial class DebugSession : IAsyncDisposable
{
    public const string AdapterId = "coreclr";
    public const string InitializeTimeoutCode = "debug.initialize-timeout";

    private static readonly TimeSpan InitializedTimeout = TimeSpan.FromSeconds(30);

    private readonly IDebugAdapterConnection _connection;
    private readonly DapClient _client;
    private readonly ILogger _logger;
    private readonly TaskCompletionSource _initialized = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<int?> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Capabilities _capabilities = new();
    private int? _exitCode;
    private int _disposed;

    private readonly Func<ProgramTerminalRequest, CancellationToken, Task<Result<int>>>? _runInTerminal;

    private DebugSession(IDebugAdapterConnection connection, ILogger logger, Func<ProgramTerminalRequest, CancellationToken, Task<Result<int>>>? runInTerminal)
    {
        _connection = connection;
        _logger = logger;
        _runInTerminal = runInTerminal;
        _client = new DapClient(connection.FromAdapter, connection.ToAdapter, logger) { ReverseRequests = OnReverseRequestAsync };
        _client.EventReceived += OnEvent;
        _client.Closed += () => _ended.TrySetResult(_exitCode);
        _ = _ended.Task.ContinueWith(ended => Ended?.Invoke(ended.Result), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>O programa parou (breakpoint, passo, exceção, pausa).</summary>
    public event Action<DebugStop>? Stopped;

    /// <summary>O programa voltou a rodar; <c>null</c> quando foram todas as threads.</summary>
    public event Action<int?>? Continued;

    public event Action<DebugOutput>? Output;

    /// <summary>A sessão acabou, com o código de saída do programa quando o debugger o deu.</summary>
    public event Action<int?>? Ended;

    /// <summary>Completa quando a sessão acaba, com o código de saída se houver.</summary>
    public Task<int?> Completion => _ended.Task;

    public bool SupportsConditionalBreakpoints => _capabilities.SupportsConditionalBreakpoints;

    /// <summary>
    /// Sobe o adaptador e faz o <c>initialize</c>. Com <paramref name="runInTerminal"/>, o programa abre num
    /// terminal da IDE (saída com cores e entrada); sem, a saída chega só pelo evento <see cref="Output"/>.
    /// </summary>
    public static async Task<Result<DebugSession>> StartAsync(
        IDebugAdapterLauncher launcher,
        ILogger? logger,
        CancellationToken cancellationToken,
        Func<ProgramTerminalRequest, CancellationToken, Task<Result<int>>>? runInTerminal = null)
    {
        var started = await launcher.StartAsync(cancellationToken).ConfigureAwait(false);
        if (started.IsFailure)
            return started.Error;

        var session = new DebugSession(started.Value, logger ?? NullLogger.Instance, runInTerminal);
        session._client.Start();
        var initialized = await session.InitializeAsync(cancellationToken).ConfigureAwait(false);
        if (initialized.IsSuccess)
            return session;

        await session.DisposeAsync().ConfigureAwait(false);
        return initialized.Error;
    }

    private async Task<Result> InitializeAsync(CancellationToken cancellationToken)
    {
        var arguments = new InitializeArguments(
            ClientId: "csharp-editor",
            ClientName: "Csharp Editor",
            AdapterId: AdapterId,
            LinesStartAt1: true,
            ColumnsStartAt1: true,
            PathFormat: "path",
            SupportsVariableType: true,
            SupportsRunInTerminalRequest: _runInTerminal is not null,
            Locale: "pt-BR");
        var result = await _client.RequestAsync("initialize", arguments, DapJsonContext.Default.InitializeArguments, DapJsonContext.Default.Capabilities, cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
            return result.Error;

        _capabilities = result.Value ?? new Capabilities();
        return Result.Success();
    }

    /// <summary>Inicia o programa com os breakpoints por arquivo e espera o debugger aceitar o <c>launch</c>.</summary>
    public Task<Result> LaunchAsync(DebugLaunch launch, IReadOnlyDictionary<string, IReadOnlyList<BreakpointRequest>> breakpoints, CancellationToken cancellationToken)
    {
        var arguments = new LaunchArguments(launch.Program, launch.Arguments, launch.WorkingDirectory, launch.Environment, StopAtEntry: false, JustMyCode: true, Console: _runInTerminal is null ? "internalConsole" : "integratedTerminal");
        return StartDebuggeeAsync("launch", JsonSerializer.SerializeToElement(arguments, DapJsonContext.Default.LaunchArguments), breakpoints, cancellationToken);
    }

    /// <summary>Anexa a um processo que já roda (o host de testes que espera o debugger).</summary>
    public Task<Result> AttachAsync(int processId, IReadOnlyDictionary<string, IReadOnlyList<BreakpointRequest>> breakpoints, CancellationToken cancellationToken) =>
        StartDebuggeeAsync("attach", JsonSerializer.SerializeToElement(new AttachArguments(processId, JustMyCode: true), DapJsonContext.Default.AttachArguments), breakpoints, cancellationToken);

    private async Task<Result> StartDebuggeeAsync(string command, JsonElement arguments, IReadOnlyDictionary<string, IReadOnlyList<BreakpointRequest>> breakpoints, CancellationToken cancellationToken)
    {
        // Alguns adaptadores só mandam 'initialized' depois do launch/attach e só respondem a ele depois do
        // configurationDone: o pedido vai antes e a resposta é esperada no fim.
        var started = _client.RequestAsync(command, arguments, cancellationToken);
        var initialized = await Task.WhenAny(_initialized.Task, started, Task.Delay(InitializedTimeout, cancellationToken)).ConfigureAwait(false);
        if (initialized == started && started.Result.IsFailure)
            return started.Result.Error;

        cancellationToken.ThrowIfCancellationRequested();
        if (!_initialized.Task.IsCompleted)
        {
            var late = await Task.WhenAny(_initialized.Task, Task.Delay(InitializedTimeout, cancellationToken)).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (late != _initialized.Task)
                return Error.Unavailable("O debugger não ficou pronto a tempo.", InitializeTimeoutCode);
        }

        foreach (var (path, requests) in breakpoints)
        {
            var set = await SetBreakpointsAsync(path, requests, cancellationToken).ConfigureAwait(false);
            if (set.IsFailure)
                LogBreakpointsFailed(_logger, path, set.Error.Message);
        }

        if (UnhandledExceptionFilters() is { Count: > 0 } filters)
        {
            var exceptions = await _client.RequestAsync("setExceptionBreakpoints", new SetExceptionBreakpointsArguments(filters), DapJsonContext.Default.SetExceptionBreakpointsArguments, cancellationToken).ConfigureAwait(false);
            if (exceptions.IsFailure)
                LogBreakpointsFailed(_logger, "exceções", exceptions.Error.Message);
        }

        if (_capabilities.SupportsConfigurationDoneRequest)
        {
            var done = await _client.RequestAsync("configurationDone", arguments: null, cancellationToken).ConfigureAwait(false);
            if (done.IsFailure)
                return done.Error;
        }

        var response = await started.ConfigureAwait(false);
        return response.IsFailure ? response.Error : Result.Success();
    }

    /// <summary>Filtros de exceção para parar só no que o programa não trata, pelos nomes que o adaptador anuncia.</summary>
    private List<string> UnhandledExceptionFilters() =>
    [
        .. from filter in _capabilities.ExceptionBreakpointFilters ?? []
           where filter.Filter.Contains("unhandled", StringComparison.OrdinalIgnoreCase)
           select filter.Filter,
    ];

    /// <summary>Troca os breakpoints de um arquivo (o DAP sempre manda a lista inteira do arquivo).</summary>
    public async Task<Result<IReadOnlyList<BreakpointState>>> SetBreakpointsAsync(string path, IReadOnlyList<BreakpointRequest> requests, CancellationToken cancellationToken)
    {
        // O caminho real: o SharpDbg não liga o breakpoint quando o caminho passa por um link simbólico (/var → /private/var).
        path = RealPath.Of(path);
        var arguments = new SetBreakpointsArguments(
            new DapSource(Path.GetFileName(path), path),
            [.. requests.Select(request => new SourceBreakpoint(request.Line, string.IsNullOrWhiteSpace(request.Condition) ? null : request.Condition))],
            SourceModified: false);
        var result = await _client.RequestAsync("setBreakpoints", arguments, DapJsonContext.Default.SetBreakpointsArguments, DapJsonContext.Default.SetBreakpointsResponse, cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
            return result.Error;

        var accepted = result.Value?.Breakpoints ?? [];
        return Result<IReadOnlyList<BreakpointState>>.Success(
        [
            .. accepted.Select((breakpoint, index) => new BreakpointState(
                breakpoint.Line ?? (index < requests.Count ? requests[index].Line : 0),
                breakpoint.Verified,
                breakpoint.Message)),
        ]);
    }

    public Task<Result> ContinueAsync(int threadId, CancellationToken cancellationToken) => ThreadCommandAsync("continue", threadId, cancellationToken);

    public Task<Result> StepOverAsync(int threadId, CancellationToken cancellationToken) => ThreadCommandAsync("next", threadId, cancellationToken);

    public Task<Result> StepIntoAsync(int threadId, CancellationToken cancellationToken) => ThreadCommandAsync("stepIn", threadId, cancellationToken);

    public Task<Result> StepOutAsync(int threadId, CancellationToken cancellationToken) => ThreadCommandAsync("stepOut", threadId, cancellationToken);

    /// <summary>Pausa; o DAP exige uma thread real (com <c>0</c> há adaptador que recusa).</summary>
    public Task<Result> PauseAsync(int threadId, CancellationToken cancellationToken) => ThreadCommandAsync("pause", threadId, cancellationToken);

    private Task<Result> ThreadCommandAsync(string command, int threadId, CancellationToken cancellationToken) =>
        _client.RequestAsync(command, new ThreadArguments(threadId), DapJsonContext.Default.ThreadArguments, cancellationToken);

    public async Task<Result<IReadOnlyList<DebugThread>>> ThreadsAsync(CancellationToken cancellationToken)
    {
        var result = await _client.RequestAsync("threads", arguments: null, cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
            return result.Error;

        var threads = result.Value?.Deserialize(DapJsonContext.Default.ThreadsResponse)?.Threads ?? [];
        return Result<IReadOnlyList<DebugThread>>.Success([.. threads.Select(thread => new DebugThread(thread.Id, thread.Name))]);
    }

    public async Task<Result<IReadOnlyList<DebugFrame>>> StackTraceAsync(int threadId, CancellationToken cancellationToken)
    {
        var result = await _client.RequestAsync("stackTrace", new StackTraceArguments(threadId, StartFrame: 0, Levels: 200), DapJsonContext.Default.StackTraceArguments, DapJsonContext.Default.StackTraceResponse, cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
            return result.Error;

        return Result<IReadOnlyList<DebugFrame>>.Success(
        [
            .. (result.Value?.StackFrames ?? []).Select(frame => new DebugFrame(frame.Id, frame.Name, frame.Source?.Path, frame.Line, frame.Column)),
        ]);
    }

    public async Task<Result<IReadOnlyList<DebugScope>>> ScopesAsync(int frameId, CancellationToken cancellationToken)
    {
        var result = await _client.RequestAsync("scopes", new ScopesArguments(frameId), DapJsonContext.Default.ScopesArguments, DapJsonContext.Default.ScopesResponse, cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
            return result.Error;

        return Result<IReadOnlyList<DebugScope>>.Success([.. (result.Value?.Scopes ?? []).Select(scope => new DebugScope(scope.Name, scope.VariablesReference, scope.Expensive))]);
    }

    public async Task<Result<IReadOnlyList<DebugVariable>>> VariablesAsync(int variablesReference, CancellationToken cancellationToken)
    {
        var result = await _client.RequestAsync("variables", new VariablesArguments(variablesReference), DapJsonContext.Default.VariablesArguments, DapJsonContext.Default.VariablesResponse, cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
            return result.Error;

        return Result<IReadOnlyList<DebugVariable>>.Success(
        [
            .. (result.Value?.Variables ?? []).Select(variable => new DebugVariable(variable.Name, variable.Value, variable.Type, variable.VariablesReference)),
        ]);
    }

    /// <summary>Avalia uma expressão no quadro dado (expressões observadas).</summary>
    public async Task<Result<DebugEvaluation>> EvaluateAsync(string expression, int? frameId, CancellationToken cancellationToken)
    {
        var result = await _client.RequestAsync("evaluate", new EvaluateArguments(expression, frameId, "watch"), DapJsonContext.Default.EvaluateArguments, DapJsonContext.Default.EvaluateResponse, cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
            return result.Error;

        return result.Value is { } value
            ? new DebugEvaluation(value.Result, value.Type, value.VariablesReference)
            : Error.Protocol($"O debugger não devolveu valor para '{expression}'.");
    }

    /// <summary>A exceção onde a thread parou, se o adaptador suportar <c>exceptionInfo</c>.</summary>
    public async Task<Result<DebugException?>> ExceptionInfoAsync(int threadId, CancellationToken cancellationToken)
    {
        if (!_capabilities.SupportsExceptionInfoRequest)
            return Result<DebugException?>.Success(null);

        var result = await _client.RequestAsync("exceptionInfo", new ThreadArguments(threadId), DapJsonContext.Default.ThreadArguments, DapJsonContext.Default.ExceptionInfoResponse, cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
            return result.Error;

        return result.Value is { } info
            ? new DebugException(info.ExceptionId, info.Description, info.Details?.FullTypeName ?? info.Details?.TypeName ?? info.ExceptionId, info.Details?.Message ?? info.Description, info.Details?.StackTrace)
            : Result<DebugException?>.Success(null);
    }

    /// <summary>Encerra o programa e a sessão.</summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _client.RequestAsync("disconnect", new DisconnectArguments(TerminateDebuggee: true), DapJsonContext.Default.DisconnectArguments, cancellationToken).ConfigureAwait(false);
        await ((Task)_ended.Task).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _ended.TrySetResult(_exitCode);
    }

    private async Task<Result<JsonElement?>> OnReverseRequestAsync(string command, JsonElement? arguments, CancellationToken cancellationToken)
    {
        if (command != "runInTerminal" || _runInTerminal is null)
            return Error.Unavailable($"A IDE não trata '{command}'.");

        var request = arguments?.Deserialize(DapJsonContext.Default.RunInTerminalArguments);
        if (request is null || request.Args.Count == 0)
            return Error.Validation("runInTerminal sem programa.");

        // Variável com valor nulo, no DAP, é para tirar do ambiente; o PTY só soma variáveis, então ela fica de fora.
        var environment = (request.Env ?? new Dictionary<string, string?>())
            .Where(variable => variable.Value is not null)
            .ToDictionary(variable => variable.Key, variable => variable.Value!, StringComparer.Ordinal);
        var started = await _runInTerminal(new ProgramTerminalRequest(request.Title ?? Path.GetFileName(request.Args[0]), request.Cwd, request.Args, environment), cancellationToken).ConfigureAwait(false);
        if (started.IsFailure)
            return started.Error;

        return JsonSerializer.SerializeToElement(new RunInTerminalResponse(started.Value, null), DapJsonContext.Default.RunInTerminalResponse);
    }

    private void OnEvent(string name, JsonElement? body)
    {
        try
        {
            switch (name)
            {
                case "initialized":
                    _initialized.TrySetResult();
                    break;
                case "stopped" when body?.Deserialize(DapJsonContext.Default.StoppedEvent) is { } stopped:
                    Stopped?.Invoke(new DebugStop(ReasonOf(stopped.Reason), stopped.ThreadId, stopped.Description, stopped.Text, stopped.AllThreadsStopped ?? false));
                    break;
                case "continued":
                    var continued = body?.Deserialize(DapJsonContext.Default.ContinuedEvent);
                    Continued?.Invoke(continued is { AllThreadsContinued: not true } ? continued.ThreadId : null);
                    break;
                case "output" when body?.Deserialize(DapJsonContext.Default.OutputEvent) is { } output:
                    Output?.Invoke(new DebugOutput(output.Category ?? "console", output.Output));
                    break;
                case "exited" when body?.Deserialize(DapJsonContext.Default.ExitedEvent) is { } exited:
                    _exitCode = exited.ExitCode;
                    break;
                case "terminated":
                    _ended.TrySetResult(_exitCode);
                    break;
            }
        }
        catch (JsonException exception)
        {
            LogInvalidEvent(_logger, name, exception.Message);
        }
    }

    internal static DebugStopReason ReasonOf(string reason) => reason switch
    {
        "breakpoint" or "function breakpoint" or "data breakpoint" or "instruction breakpoint" => DebugStopReason.Breakpoint,
        "step" or "goto" => DebugStopReason.Step,
        "exception" => DebugStopReason.Exception,
        "pause" => DebugStopReason.Pause,
        "entry" => DebugStopReason.Entry,
        _ => DebugStopReason.Other,
    };

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;

        _ended.TrySetResult(_exitCode);
        await _client.DisposeAsync().ConfigureAwait(false);
        await _connection.DisposeAsync().ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Breakpoints de {Path} não foram aceitos: {Reason}")]
    private static partial void LogBreakpointsFailed(ILogger logger, string path, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Evento {Event} do debugger ignorado: {Reason}")]
    private static partial void LogInvalidEvent(ILogger logger, string @event, string reason);
}