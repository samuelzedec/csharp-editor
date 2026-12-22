using System.Diagnostics;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.Protocol.JsonRpc;
using Csharp.Editor.Protocol.Lsp;
using Csharp.Editor.Protocol.Lsp.Client;
using Csharp.Editor.Protocol.Lsp.Messages;
using Csharp.Editor.Protocol.Tracing;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.Protocol.Roslyn;

public sealed class RoslynLanguageServerHost(
    RoslynServerOptions options,
    IEnumerable<ILanguageServerFeature> features,
    ILoggerFactory loggerFactory)
    : ILanguageServerHost
{
    private readonly ILogger _logger = loggerFactory.CreateLogger<RoslynLanguageServerHost>();
    private readonly IReadOnlyList<ILanguageServerFeature> _features = [.. features];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private Session? _session;
    private int _restartAttempts;
    private int _disposed;

    public ServerStatus Status { get; private set; } = ServerStatus.Stopped;

    public SolutionTarget? Target { get; private set; }

    public int? ServerProcessId => _session?.ServerProcessId;

    public event Action<ServerStatus>? StatusChanged;

    public event Action<TimeSpan>? ProjectsInitialized;

    public event Action<IReadOnlyList<ServerProgress>>? ProgressChanged;

    public async Task<Result> OpenAsync(string path, CancellationToken cancellationToken)
    {
        var target = await Task.Run(() => SolutionTarget.Resolve(path), cancellationToken).ConfigureAwait(false);
        if (target.IsFailure)
            return target.Error;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopSessionAsync().ConfigureAwait(false);
            Target = target.Value;
            _restartAttempts = 0;
            var started = await StartSessionAsync(target.Value, cancellationToken).ConfigureAwait(false);
            if (started.IsFailure)
                SetStatus(ServerStatus.Error);

            return started;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task CloseAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopSessionAsync().ConfigureAwait(false);
            Target = null;
            SetStatus(ServerStatus.Stopped);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Result> StartSessionAsync(SolutionTarget target, CancellationToken cancellationToken)
    {
        SetStatus(ServerStatus.Starting);

        var startInfo = RoslynServerLauncher.CreateStartInfo(options);
        if (startInfo.IsFailure)
        {
            RoslynLog.StartFailed(_logger, startInfo.Error.Message);
            return startInfo.Error;
        }

        RoslynLog.Starting(_logger, startInfo.Value.FileName, startInfo.Value.WorkingDirectory);
        Process process;
        try
        {
            process = Process.Start(startInfo.Value) ?? throw new InvalidOperationException("Process.Start retornou nulo.");
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            RoslynLog.StartFailed(_logger, exception.Message);
            return Error.Unavailable($"Não foi possível iniciar o servidor: {exception.Message}", RoslynCodes.StartFailed);
        }

        var trace = FileProtocolTrace.FromEnvironment(options.LogsDirectory);
        var session = new Session(process, CreateConnection(process, trace), trace);
        _session = session;
        ConfigureConnection(session);
        session.Connection.Start();
        session.StandardErrorPump = PumpStandardErrorAsync(process);

        var initialized = await InitializeAsync(session, target, cancellationToken).ConfigureAwait(false);
        if (initialized.IsFailure)
        {
            await StopSessionAsync().ConfigureAwait(false);
            return initialized;
        }

        session.Monitor = MonitorAsync(session);
        return Result.Success();
    }

    private JsonRpcConnection CreateConnection(Process process, IProtocolTrace trace) =>
        JsonRpcConnection.FromStreams(
            process.StandardOutput.BaseStream,
            process.StandardInput.BaseStream,
            loggerFactory.CreateLogger<JsonRpcConnection>(),
            trace);

    private void ConfigureConnection(Session session)
    {
        var connection = session.Connection;
        DefaultServerRequestHandlers.Register(
            connection,
            registrations =>
            {
                foreach (var feature in _features.OfType<ICapabilityRegistrationHandler>())
                    feature.OnRegistrations(registrations);
            },
            RoslynConfiguration.Values,
            unregistrations =>
            {
                foreach (var feature in _features.OfType<ICapabilityRegistrationHandler>())
                    feature.OnUnregistrations(unregistrations);
            });

        connection.AddNotificationHandler(RoslynMethods.ProjectInitializationComplete, (_, _) =>
        {
            if (_session != session)
                return ValueTask.CompletedTask;

            var elapsed = Stopwatch.GetElapsedTime(session.OpenTimestamp);
            RoslynLog.ProjectsInitialized(_logger, (long)elapsed.TotalMilliseconds);
            _restartAttempts = 0;
            SetStatus(ServerStatus.Ready);
            ProjectsInitialized?.Invoke(elapsed);
            return ValueTask.CompletedTask;
        });

        connection.AddNotificationHandler(LspMethods.LogMessage, LspJsonContext.Default.LogMessageParams, (parameters, _) =>
        {
            if (parameters is not null)
            {
                RoslynLog.ServerLog(_logger, parameters.Message);
                foreach (var feature in _features.OfType<Lsp.Diagnostics.DiagnosticsFeature>())
                    feature.OnServerLog(parameters.Message);
            }
            return ValueTask.CompletedTask;
        });

        connection.AddNotificationHandler(LspMethods.Progress, LspJsonContext.Default.ProgressParams, (parameters, _) =>
        {
            if (parameters is null || _session != session)
                return ValueTask.CompletedTask;

            foreach (var feature in _features.OfType<Lsp.Diagnostics.DiagnosticsFeature>())
                feature.OnProgress(parameters);

            if (session.Progress.Apply(parameters))
                ProgressChanged?.Invoke(session.Progress.Snapshot());

            return ValueTask.CompletedTask;
        });

        connection.AddNotificationHandler(RoslynMethods.ShowToast, LspJsonContext.Default.ShowToastParams, (parameters, _) =>
        {
            if (parameters is not null)
                RoslynLog.ServerToast(_logger, parameters.Message);
            return ValueTask.CompletedTask;
        });

        foreach (var feature in _features)
            feature.Configure(connection);
    }

    private async Task<Result> InitializeAsync(Session session, SolutionTarget target, CancellationToken cancellationToken)
    {
        var rootUri = DocumentUri.FromFilePath(target.RootDirectory).Value;
        var initialize = await session.Connection.SendRequestAsync(
            LspMethods.Initialize,
            new InitializeParams
            {
                ProcessId = Environment.ProcessId,
                ClientInfo = new ClientInfo { Name = "Csharp.Editor", Version = typeof(RoslynLanguageServerHost).Assembly.GetName().Version?.ToString() },
                Locale = "pt-BR",
                RootUri = rootUri,
                WorkspaceFolders = [new WorkspaceFolder { Uri = rootUri, Name = target.DisplayName }],
                Capabilities = ClientCapabilitiesFactory.Create(),
                InitializationOptions = new InitializationOptions { AutoLoadProjects = 0 },
            },
            LspJsonContext.Default.InitializeParams,
            LspJsonContext.Default.InitializeResult,
            cancellationToken).ConfigureAwait(false);

        if (initialize.IsFailure)
            return Error.Unavailable($"O servidor não respondeu ao initialize: {initialize.Error.Message}", RoslynCodes.InitializeFailed);

        RoslynLog.Initialized(_logger, initialize.Value?.ServerInfo?.Name ?? "?", initialize.Value?.ServerInfo?.Version);
        await session.Connection.SendNotificationAsync(LspMethods.Initialized, EmptyParams.Instance, LspJsonContext.Default.EmptyParams, cancellationToken).ConfigureAwait(false);

        foreach (var feature in _features)
        {
            try
            {
                await feature.OnSessionReadyAsync(session.Connection, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                RoslynLog.FeatureFailed(_logger, exception);
            }
        }

        SetStatus(ServerStatus.LoadingProjects);
        session.OpenTimestamp = Stopwatch.GetTimestamp();
        await SendOpenAsync(session.Connection, target, cancellationToken).ConfigureAwait(false);
        return Result.Success();
    }

    private async Task SendOpenAsync(JsonRpcConnection connection, SolutionTarget target, CancellationToken cancellationToken)
    {
        if (target.SolutionPath is { } solution)
        {
            RoslynLog.OpeningSolution(_logger, solution);
            await connection.SendNotificationAsync(
                RoslynMethods.OpenSolution,
                new OpenSolutionParams { Solution = DocumentUri.FromFilePath(solution).Value },
                LspJsonContext.Default.OpenSolutionParams,
                cancellationToken).ConfigureAwait(false);
            return;
        }

        RoslynLog.OpeningSolution(_logger, target.RootDirectory);
        await connection.SendNotificationAsync(
            RoslynMethods.OpenProject,
            new OpenProjectParams { Projects = [.. target.ProjectPaths.Select(project => DocumentUri.FromFilePath(project).Value)] },
            LspJsonContext.Default.OpenProjectParams,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task MonitorAsync(Session session)
    {
        await Task.WhenAny(session.Connection.Completion, session.Process.WaitForExitAsync()).ConfigureAwait(false);
        if (session.IsStopping || _lifetime.IsCancellationRequested)
            return;

        int? exitCode = session.Process.HasExited ? session.Process.ExitCode : null;
        RoslynLog.Crashed(_logger, exitCode);
        await RestartAfterCrashAsync(session).ConfigureAwait(false);
    }

    private async Task RestartAfterCrashAsync(Session crashed)
    {
        try
        {
            await _gate.WaitAsync(_lifetime.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            if (_session != crashed)
                return;

            await StopSessionAsync().ConfigureAwait(false);
            SetStatus(ServerStatus.Error);

            while (Target is { } target && _restartAttempts < options.RestartBackoff.Count)
            {
                var delay = options.RestartBackoff[_restartAttempts++];
                RoslynLog.Restarting(_logger, _restartAttempts, options.RestartBackoff.Count, (long)delay.TotalMilliseconds);
                await Task.Delay(delay, _lifetime.Token).ConfigureAwait(false);

                var started = await StartSessionAsync(target, _lifetime.Token).ConfigureAwait(false);
                if (started.IsSuccess)
                    return;

                SetStatus(ServerStatus.Error);
            }

            RoslynLog.GaveUp(_logger, options.RestartBackoff.Count);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task StopSessionAsync()
    {
        if (_session is not { } session)
            return;

        _session = null;
        session.IsStopping = true;
        if (session.Progress.Clear())
            ProgressChanged?.Invoke([]);
        foreach (var feature in _features)
            feature.OnSessionEnded();

        if (!session.Process.HasExited)
        {
            using var timeout = new CancellationTokenSource(options.ShutdownTimeout);
            try
            {
                // Depois do shutdown respondido não há mais trabalho a perder. O exit faria o servidor sair
                // sozinho e deixar os BuildHost do MSBuild órfãos (filhos dele, fora do alcance do KillTree
                // depois que ele sai): a árvore é encerrada inteira enquanto ainda está ligada.
                var shutdown = await session.Connection.SendRequestAsync(LspMethods.Shutdown, timeout.Token).ConfigureAwait(false);
                if (shutdown.IsSuccess)
                    KillTree(session.Process);

                await session.Process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException)
            {
            }
        }

        KillTree(session.Process);
        await session.Connection.DisposeAsync().ConfigureAwait(false);
        if (session.Trace is IAsyncDisposable trace)
            await trace.DisposeAsync().ConfigureAwait(false);

        session.Process.Dispose();
    }

    private static void KillTree(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }
    }

    private async Task PumpStandardErrorAsync(Process process)
    {
        try
        {
            while (await process.StandardError.ReadLineAsync(_lifetime.Token).ConfigureAwait(false) is { } line)
                RoslynLog.ServerStandardError(_logger, line);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException or InvalidOperationException)
        {
        }
    }

    private void SetStatus(ServerStatus status)
    {
        if (Status == status)
            return;

        Status = status;
        StatusChanged?.Invoke(status);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;

        await _lifetime.CancelAsync().ConfigureAwait(false);
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopSessionAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        _lifetime.Dispose();
    }

    private sealed class Session(Process process, JsonRpcConnection connection, IProtocolTrace trace)
    {
        public Process Process { get; } = process;
        public JsonRpcConnection Connection { get; } = connection;
        public IProtocolTrace Trace { get; } = trace;
        public WorkDoneProgressTracker Progress { get; } = new();
        public int? ServerProcessId { get; } = process.Id;
        public volatile bool IsStopping;
        public long OpenTimestamp;
        public Task? Monitor;
        public Task? StandardErrorPump;
    }
}