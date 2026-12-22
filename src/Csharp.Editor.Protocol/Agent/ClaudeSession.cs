using System.Buffers;
using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Text.Json;

using Csharp.Editor.Core.Agent;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Protocol.JsonRpc;
using Csharp.Editor.Protocol.Tracing;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.Protocol.Agent;

/// <summary>
/// Conversa com o Claude Code (ADR-0015). Um processo atende vários turnos; quando ele termina
/// (interrupção ou queda), o próximo envio inicia outro retomando a mesma conversa.
/// </summary>
public sealed class ClaudeSession : IAgentSession
{
    public const string TraceFileName = "claude-trace.log";

    private static readonly TimeSpan ControlTimeout = TimeSpan.FromSeconds(15);

    private readonly IClaudeLauncher _launcher;
    private readonly ILogger _logger;
    private readonly IProtocolTrace _trace;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IAsyncDisposable? _owned;
    private Run? _run;
    private string? _workingDirectory;
    private string? _model;
    private string? _effort;
    private int _nextRequest;
    private int _disposed;

    /// <param name="tools">Servidor MCP da conversa; quem cria a sessão continua dono dele.</param>
    public ClaudeSession(ClaudeOptions options, AgentSessionOptions session, Mcp.McpServer tools, ILoggerFactory loggerFactory)
        : this(options, session, tools, loggerFactory, owned: null)
    {
    }

    internal ClaudeSession(ClaudeOptions options, AgentSessionOptions session, Mcp.McpServer tools, ILoggerFactory loggerFactory, IAsyncDisposable? owned)
        : this(
            new ClaudeLauncher(options, session, tools, loggerFactory.CreateLogger<ClaudeSession>()),
            loggerFactory.CreateLogger<ClaudeSession>(),
            FileProtocolTrace.FromEnvironment(options.LogsDirectory, TraceFileName),
            owned)
    {
        (_model, _effort) = (session.Model, session.Effort);
    }

    internal ClaudeSession(IClaudeLauncher launcher, ILogger logger, IProtocolTrace trace, IAsyncDisposable? owned = null) =>
        (_launcher, _logger, _trace, _owned) = (launcher, logger, trace, owned);

    public string? SessionId { get; private set; }

    public event Action<AgentEvent>? EventReceived;

    public async Task<Result> StartAsync(string workingDirectory, string? resumeSessionId, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopRunAsync().ConfigureAwait(false);
            var account = await _launcher.CheckAccountAsync(cancellationToken).ConfigureAwait(false);
            if (account.IsFailure)
                return account;

            _workingDirectory = workingDirectory;
            SessionId = resumeSessionId;
            return await StartRunAsync(workingDirectory).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Result> SendAsync(string message, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_workingDirectory is not { } workingDirectory)
                return Error.Unavailable("A conversa com o Claude ainda não começou.", ClaudeCodes.NotRunning);

            if (_run is { IsInterrupting: true } interrupted)
                await interrupted.Completion.WaitAsync(cancellationToken).ConfigureAwait(false);

            if (_run is null or { Completion.IsCompleted: true } && await StartRunAsync(workingDirectory).ConfigureAwait(false) is { IsFailure: true } failed)
                return failed;

            _run!.IsTurnActive = true;
            await _run.Writer.WriteAsync(UserMessage(message), cancellationToken).ConfigureAwait(false);
            return Result.Success();
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
            return Error.Unavailable($"Não foi possível falar com o Claude Code: {exception.Message}", ClaudeCodes.NotRunning);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task InterruptAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_run is not { Completion.IsCompleted: false } run)
                return;

            run.IsInterrupting = true;
            run.Process.Interrupt();
            _ = ResumeAfterInterruptAsync(run);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Deixa o processo da conversa retomada pronto antes do próximo envio, que assim não espera a carga.</summary>
    private async Task ResumeAfterInterruptAsync(Run interrupted)
    {
        await interrupted.Completion.ConfigureAwait(false);
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_run == interrupted && _workingDirectory is { } workingDirectory)
                await StartRunAsync(workingDirectory).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<Result> SetModelAsync(string model, CancellationToken cancellationToken) =>
        ChangeAsync(() => _model = model, id => ClaudeControl.SetModelRequest(id, model), cancellationToken);

    public Task<Result> SetEffortAsync(string effort, CancellationToken cancellationToken) =>
        ChangeAsync(() => _effort = effort, id => ClaudeControl.SetEffortRequest(id, effort), cancellationToken);

    /// <summary>
    /// Guarda a escolha para os próximos processos e, com um aberto, aplica nele sem reiniciar. Sem resposta
    /// do processo, a escolha vale a partir do próximo que abrir.
    /// </summary>
    private async Task<Result> ChangeAsync(Action remember, Func<string, byte[]> request, CancellationToken cancellationToken)
    {
        Run? run;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            remember();
            run = _run is { Completion.IsCompleted: false, IsInterrupting: false } open ? open : null;
        }
        finally
        {
            _gate.Release();
        }

        if (run is null)
            return Result.Success();

        var response = await ControlAsync(run, request, cancellationToken).ConfigureAwait(false);
        return response switch
        {
            null => Error.Unavailable("O Claude Code não respondeu à troca; ela vale quando a conversa recomeçar.", ClaudeCodes.NotRunning),
            { Error: { } error } => Error.Validation($"O Claude Code recusou a troca: {error}", ClaudeCodes.Refused),
            _ => Result.Success(),
        };
    }

    /// <summary>Manda um pedido de controle e espera a resposta com o mesmo id. Nulo se não vier a tempo.</summary>
    private async Task<ControlResponse?> ControlAsync(Run run, Func<string, byte[]> request, CancellationToken cancellationToken)
    {
        var id = $"ide-{Interlocked.Increment(ref _nextRequest)}";
        var answer = new TaskCompletionSource<ControlResponse?>(TaskCreationOptions.RunContinuationsAsynchronously);
        run.Pending[id] = answer;
        try
        {
            var payload = request(id);
            _trace.Sent(payload);
            await run.Writer.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            return await answer.Task.WaitAsync(ControlTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or IOException or ObjectDisposedException or InvalidOperationException)
        {
            AgentLog.ControlFailed(_logger, exception.Message);
            return null;
        }
        finally
        {
            run.Pending.TryRemove(id, out _);
        }
    }

    /// <summary>Logo que o processo abre: os modelos da conta e o que está valendo, para os seletores.</summary>
    private async Task AnnounceCapabilitiesAsync(Run run)
    {
        var initialize = await ControlAsync(run, id => ClaudeControl.Request(id, ClaudeControl.Initialize), CancellationToken.None).ConfigureAwait(false);
        var settings = await ControlAsync(run, id => ClaudeControl.Request(id, ClaudeControl.GetSettings), CancellationToken.None).ConfigureAwait(false);
        if (ClaudeControl.Capabilities(initialize?.Body, settings?.Body) is { } capabilities)
            Raise(run, capabilities);

        await AnnounceContextAsync(run).ConfigureAwait(false);
    }

    /// <summary>Ocupação da janela de contexto, para o medidor da caixa de mensagem.</summary>
    private async Task AnnounceContextAsync(Run run)
    {
        if (run.IsStopping)
            return;

        var usage = await ControlAsync(run, id => ClaudeControl.Request(id, ClaudeControl.GetContextUsage), CancellationToken.None).ConfigureAwait(false);
        if (ClaudeControl.Context(usage?.Body) is { } context)
            Raise(run, new AgentContextChanged(context));
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopRunAsync().ConfigureAwait(false);
            _workingDirectory = null;
            SessionId = null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<Result> StartRunAsync(string workingDirectory)
    {
        await StopRunAsync().ConfigureAwait(false);
        var process = _launcher.Start(workingDirectory, SessionId, _model, _effort);
        if (process.IsFailure)
            return process.Error;

        var run = new Run(process.Value);
        _run = run;
        run.Completion = Task.Run(() => ReadAsync(run));
        _ = AnnounceCapabilitiesAsync(run);
        return Result.Success();
    }

    private async Task ReadAsync(Run run)
    {
        var reader = new LineMessageReader(PipeReader.Create(run.Process.Output));
        try
        {
            while (await reader.ReadAsync(CancellationToken.None).ConfigureAwait(false) is { } line)
            {
                _trace.Received(line);
                foreach (var received in Parse(run, line))
                {
                    if (received is AgentSessionStarted started && !run.IsStopping)
                    {
                        AgentLog.SessionStarted(_logger, started.Version, started.SessionId);
                        SessionId = started.SessionId;
                    }

                    if (received is AgentTurnFinished)
                        run.IsTurnActive = false;

                    Raise(run, received);
                    if (received is AgentTurnFinished)
                        _ = AnnounceContextAsync(run);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidDataException or InvalidOperationException)
        {
            if (!run.IsStopping)
                AgentLog.ReadFailed(_logger, exception);
        }

        foreach (var pending in run.Pending.Values)
            pending.TrySetResult(null);

        if (run.IsStopping)
            return;

        var (exitCode, detail) = await run.Process.WaitForExitAsync().ConfigureAwait(false);
        if (run.IsInterrupting)
        {
            if (run.IsTurnActive)
                Raise(run, new AgentTurnFinished(AgentTurnOutcome.Interrupted, null));

            return;
        }

        AgentLog.Exited(_logger, exitCode);
        Raise(run, new AgentProcessExited(exitCode, detail));
    }

    private IReadOnlyList<AgentEvent> Parse(Run run, byte[] line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            if (ClaudeControl.Response(document.RootElement) is { } response)
            {
                if (run.Pending.TryGetValue(response.RequestId, out var waiting))
                    waiting.TrySetResult(response);

                return [];
            }

            return ClaudeEventMapper.Map(document.RootElement);
        }
        catch (JsonException exception)
        {
            AgentLog.InvalidMessage(_logger, exception);
            return [];
        }
    }

    private void Raise(Run run, AgentEvent received)
    {
        if (run.IsStopping)
            return;

        try
        {
            EventReceived?.Invoke(received);
        }
        catch (Exception exception)
        {
            AgentLog.HandlerFailed(_logger, exception);
        }
    }

    private async Task StopRunAsync()
    {
        if (_run is not { } run)
            return;

        _run = null;
        run.IsStopping = true;
        if (run is { IsTurnActive: true, Completion.IsCompleted: false })
            run.Process.Interrupt();

        await run.Process.DisposeAsync().ConfigureAwait(false);
        await run.Completion.ConfigureAwait(false);
        await run.Writer.DisposeAsync().ConfigureAwait(false);
    }

    private byte[] UserMessage(string text)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "user");
            writer.WriteStartObject("message");
            writer.WriteString("role", "user");
            writer.WriteStartArray("content");
            writer.WriteStartObject();
            writer.WriteString("type", "text");
            writer.WriteString("text", text);
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteNull("parent_tool_use_id");
            writer.WriteEndObject();
        }

        _trace.Sent(buffer.WrittenSpan);
        return buffer.WrittenSpan.ToArray();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;

        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        if (_owned is not null)
            await _owned.DisposeAsync().ConfigureAwait(false);

        if (_trace is IAsyncDisposable trace)
            await trace.DisposeAsync().ConfigureAwait(false);
    }

    private sealed class Run(IClaudeProcess process)
    {
        public IClaudeProcess Process { get; } = process;
        public MessageWriter Writer { get; } = new(PipeWriter.Create(process.Input), MessageFraming.Lines);
        public Task Completion { get; set; } = Task.CompletedTask;
        public ConcurrentDictionary<string, TaskCompletionSource<ControlResponse?>> Pending { get; } = new(StringComparer.Ordinal);
        public volatile bool IsStopping;
        public volatile bool IsInterrupting;
        public volatile bool IsTurnActive;
    }
}