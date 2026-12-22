using System.Buffers;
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

    private readonly IClaudeLauncher _launcher;
    private readonly ILogger _logger;
    private readonly IProtocolTrace _trace;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IAsyncDisposable? _owned;
    private Run? _run;
    private string? _workingDirectory;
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
        var process = _launcher.Start(workingDirectory, SessionId);
        if (process.IsFailure)
            return process.Error;

        var run = new Run(process.Value);
        _run = run;
        run.Completion = Task.Run(() => ReadAsync(run));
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
                foreach (var received in Parse(line))
                {
                    if (received is AgentSessionStarted started && !run.IsStopping)
                    {
                        AgentLog.SessionStarted(_logger, started.Version, started.SessionId);
                        SessionId = started.SessionId;
                    }

                    if (received is AgentTurnFinished)
                        run.IsTurnActive = false;

                    Raise(run, received);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidDataException or InvalidOperationException)
        {
            if (!run.IsStopping)
                AgentLog.ReadFailed(_logger, exception);
        }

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

    private IReadOnlyList<AgentEvent> Parse(byte[] line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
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
        public volatile bool IsStopping;
        public volatile bool IsInterrupting;
        public volatile bool IsTurnActive;
    }
}