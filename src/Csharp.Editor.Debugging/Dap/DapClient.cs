using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Protocol.JsonRpc;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.Debugging.Dap;

/// <summary>
/// Cliente do Debug Adapter Protocol sobre um par de fluxos com <c>Content-Length</c> (ADR-0025).
/// Segue o protocolo, não a ordem de eventos de um adaptador: respostas casam pelo <c>request_seq</c> e
/// eventos chegam por <see cref="EventReceived"/>, na thread de leitura.
/// </summary>
internal sealed partial class DapClient : IAsyncDisposable
{
    public const string RequestFailedCode = "debug.request-failed";
    public const string DisconnectedCode = "debug.disconnected";

    private readonly MessageReader _reader;
    private readonly MessageWriter _writer;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<DapIncoming>> _pending = new();
    private readonly CancellationTokenSource _stop = new();
    private Task _readLoop = Task.CompletedTask;
    private int _seq;
    private int _closed;

    public DapClient(Stream fromAdapter, Stream toAdapter, ILogger? logger = null)
    {
        _reader = new MessageReader(PipeReader.Create(fromAdapter));
        _writer = new MessageWriter(PipeWriter.Create(toAdapter));
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Evento do adaptador: nome e corpo (pode faltar).</summary>
    public event Action<string, JsonElement?>? EventReceived;

    /// <summary>Trata pedidos reversos do adaptador: comando, argumentos e o corpo da resposta.</summary>
    public Func<string, JsonElement?, CancellationToken, Task<Result<JsonElement?>>>? ReverseRequests { get; set; }

    /// <summary>O fluxo do adaptador terminou (o processo saiu ou a conexão caiu).</summary>
    public event Action? Closed;

    public void Start() => _readLoop = Task.Run(ReadLoopAsync);

    /// <summary>Manda um pedido e espera a resposta; falha do adaptador vira <see cref="Result"/>.</summary>
    public async Task<Result<JsonElement?>> RequestAsync(string command, JsonElement? arguments, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _closed) == 1)
            return Error.Unavailable("O debugger não está mais conectado.", DisconnectedCode);

        var seq = Interlocked.Increment(ref _seq);
        var completion = new TaskCompletionSource<DapIncoming>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[seq] = completion;
        try
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(new DapOutgoingRequest(seq, command, arguments), DapJsonContext.Default.DapOutgoingRequest);
            LogSent(_logger, command, seq);
            await _writer.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            var response = await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (response.Success)
                return response.Body;

            return Error.Failure($"O debugger recusou '{command}': {response.Message ?? "sem detalhe"}", RequestFailedCode);
        }
        catch (IOException exception)
        {
            return Error.Unavailable($"O debugger não está mais conectado: {exception.Message}", DisconnectedCode);
        }
        finally
        {
            _pending.TryRemove(seq, out _);
        }
    }

    /// <summary>Pedido com argumentos e corpo da resposta tipados.</summary>
    public async Task<Result<TResponse?>> RequestAsync<TArguments, TResponse>(
        string command,
        TArguments arguments,
        JsonTypeInfo<TArguments> argumentsType,
        JsonTypeInfo<TResponse> responseType,
        CancellationToken cancellationToken)
    {
        var result = await RequestAsync(command, JsonSerializer.SerializeToElement(arguments, argumentsType), cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
            return result.Error;

        return result.Value is { } body ? body.Deserialize(responseType) : default;
    }

    /// <summary>Pedido com argumentos tipados e sem corpo na resposta.</summary>
    public async Task<Result> RequestAsync<TArguments>(string command, TArguments arguments, JsonTypeInfo<TArguments> argumentsType, CancellationToken cancellationToken)
    {
        var result = await RequestAsync(command, JsonSerializer.SerializeToElement(arguments, argumentsType), cancellationToken).ConfigureAwait(false);
        return result.IsFailure ? result.Error : Result.Success();
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (await _reader.ReadAsync(_stop.Token).ConfigureAwait(false) is { } payload)
                Dispatch(payload);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or InvalidDataException or ObjectDisposedException)
        {
            if (!_stop.IsCancellationRequested)
                LogReadFailed(_logger, exception.Message);
        }

        Close();
    }

    private void Dispatch(byte[] payload)
    {
        DapIncoming? message;
        try
        {
            message = JsonSerializer.Deserialize(payload, DapJsonContext.Default.DapIncoming);
        }
        catch (JsonException exception)
        {
            LogInvalidMessage(_logger, exception.Message);
            return;
        }

        switch (message)
        {
            case { Type: "response" } response when _pending.TryGetValue(response.RequestSeq, out var completion):
                completion.TrySetResult(response);
                break;
            case { Type: "event", Event: { } name } incoming:
                LogEvent(_logger, name);
                EventReceived?.Invoke(name, incoming.Body);
                break;
            case { Type: "request", Command: { } command } reverse:
                _ = AnswerReverseAsync(reverse.Seq, command, reverse.Arguments);
                break;
        }
    }

    /// <summary>
    /// Pedido reverso do adaptador (ex.: <c>runInTerminal</c>): vai para <see cref="ReverseRequests"/>; sem
    /// quem trate, a resposta diz que a IDE não faz.
    /// </summary>
    private async Task AnswerReverseAsync(int requestSeq, string command, JsonElement? arguments)
    {
        Result<JsonElement?> result = Error.Unavailable("Não suportado pela IDE.");
        if (ReverseRequests is { } handler)
        {
            try
            {
                result = await handler(command, arguments, _stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        var response = new DapOutgoingResponse(
            Interlocked.Increment(ref _seq),
            requestSeq,
            result.IsSuccess,
            command,
            result.IsFailure ? result.Error.Message : null,
            result.IsSuccess ? result.Value : null);
        try
        {
            await _writer.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(response, DapJsonContext.Default.DapOutgoingResponse), _stop.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException)
        {
        }
    }

    private void Close()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 1)
            return;

        foreach (var (_, completion) in _pending)
            completion.TrySetException(new IOException("O debugger encerrou a conexão."));

        Closed?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _readLoop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Close();
        await _writer.DisposeAsync().ConfigureAwait(false);
        _stop.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Trace, Message = "DAP → {Command} ({Seq})")]
    private static partial void LogSent(ILogger logger, string command, int seq);

    [LoggerMessage(Level = LogLevel.Trace, Message = "DAP ← evento {Event}")]
    private static partial void LogEvent(ILogger logger, string @event);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Mensagem DAP inválida: {Reason}")]
    private static partial void LogInvalidMessage(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Leitura do debugger falhou: {Reason}")]
    private static partial void LogReadFailed(ILogger logger, string reason);
}