using System.Buffers;
using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Channels;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Protocol.Tracing;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.Protocol.JsonRpc;

/// <summary>
/// Conexão JSON-RPC 2.0 bidirecional: requests do cliente com correlação por id e cancelamento
/// (<c>$/cancelRequest</c>), notificações processadas em ordem e requests vindos do servidor,
/// que sempre recebem resposta (desconhecidos → <c>MethodNotFound</c>).
/// </summary>
public sealed class JsonRpcConnection : IAsyncDisposable
{
    private const string CancelRequestMethod = "$/cancelRequest";

    private readonly IMessageReader _reader;
    private readonly MessageWriter _writer;
    private readonly PipeReader _input;
    private readonly IProtocolTrace _trace;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<long, PendingRequest> _pending = new();
    private readonly ConcurrentDictionary<JsonRpcId, CancellationTokenSource> _incoming = new();
    private readonly Dictionary<string, RequestHandler> _requestHandlers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NotificationHandler> _notificationHandlers = new(StringComparer.Ordinal);
    private readonly Channel<IncomingMessage> _notifications = Channel.CreateUnbounded<IncomingMessage>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _lifetime = new();
    private long _nextId;
    private Task? _readLoop;
    private Task? _notificationLoop;
    private int _disposed;

    public JsonRpcConnection(PipeReader input, PipeWriter output, ILogger logger, IProtocolTrace? trace = null, MessageFraming framing = MessageFraming.ContentLength)
    {
        _input = input;
        _reader = framing == MessageFraming.Lines ? new LineMessageReader(input) : new MessageReader(input);
        _writer = new MessageWriter(output, framing);
        _logger = logger;
        _trace = trace ?? NullProtocolTrace.Instance;
    }

    public static JsonRpcConnection FromStreams(Stream input, Stream output, ILogger logger, IProtocolTrace? trace = null, MessageFraming framing = MessageFraming.ContentLength) =>
        new(PipeReader.Create(input), PipeWriter.Create(output), logger, trace, framing);

    /// <summary>Completa quando o servidor fecha o fluxo ou a leitura falha.</summary>
    public Task Completion => _readLoop ?? Task.CompletedTask;

    public void AddRequestHandler(string method, RequestHandler handler)
    {
        EnsureNotStarted();
        _requestHandlers[method] = handler;
    }

    public void AddNotificationHandler(string method, NotificationHandler handler)
    {
        EnsureNotStarted();
        _notificationHandlers[method] = handler;
    }

    public void AddRequestHandler<TParams, TResult>(
        string method,
        JsonTypeInfo<TParams> paramsType,
        JsonTypeInfo<TResult> resultType,
        Func<TParams?, CancellationToken, ValueTask<TResult>> handler) =>
        AddRequestHandler(method, async (parameters, cancellationToken) =>
        {
            var typed = parameters is { } element ? element.Deserialize(paramsType) : default;
            var result = await handler(typed, cancellationToken).ConfigureAwait(false);
            return RequestHandlerResult.FromJson(JsonSerializer.SerializeToUtf8Bytes(result, resultType));
        });

    public void AddNotificationHandler<TParams>(
        string method,
        JsonTypeInfo<TParams> paramsType,
        Func<TParams?, CancellationToken, ValueTask> handler) =>
        AddNotificationHandler(method, (parameters, cancellationToken) =>
            handler(parameters is { } element ? element.Deserialize(paramsType) : default, cancellationToken));

    public void Start()
    {
        EnsureNotStarted();
        _notificationLoop = Task.Run(ProcessNotificationsAsync);
        _readLoop = Task.Run(ReadLoopAsync);
    }

    public async Task<Result<TResult?>> SendRequestAsync<TParams, TResult>(
        string method,
        TParams parameters,
        JsonTypeInfo<TParams> paramsType,
        JsonTypeInfo<TResult> resultType,
        CancellationToken cancellationToken)
    {
        var response = await SendRequestCoreAsync(method, writer => JsonSerializer.Serialize(writer, parameters, paramsType), cancellationToken).ConfigureAwait(false);
        if (response.IsFailure)
            return response.Error;

        if (response.Value is not { ValueKind: not JsonValueKind.Null } element)
            return Result<TResult?>.Success(default);

        try
        {
            return Result<TResult?>.Success(element.Deserialize(resultType));
        }
        catch (JsonException exception)
        {
            return Error.Protocol($"Resposta inválida para {method}: {exception.Message}", JsonRpcCodes.InvalidResponse);
        }
    }

    public async Task<Result> SendRequestAsync<TParams>(
        string method,
        TParams parameters,
        JsonTypeInfo<TParams> paramsType,
        CancellationToken cancellationToken)
    {
        var response = await SendRequestCoreAsync(method, writer => JsonSerializer.Serialize(writer, parameters, paramsType), cancellationToken).ConfigureAwait(false);
        return response.IsFailure ? response.Error : Result.Success();
    }

    public async Task<Result> SendRequestAsync(string method, CancellationToken cancellationToken)
    {
        var response = await SendRequestCoreAsync(method, writeParams: null, cancellationToken).ConfigureAwait(false);
        return response.IsFailure ? response.Error : Result.Success();
    }

    public ValueTask SendNotificationAsync<TParams>(string method, TParams parameters, JsonTypeInfo<TParams> paramsType, CancellationToken cancellationToken) =>
        WriteMessageAsync(writer =>
        {
            WriteHeader(writer, id: null, method);
            writer.WritePropertyName("params");
            JsonSerializer.Serialize(writer, parameters, paramsType);
        }, cancellationToken);

    public ValueTask SendNotificationAsync(string method, CancellationToken cancellationToken) =>
        WriteMessageAsync(writer => WriteHeader(writer, id: null, method), cancellationToken);

    private async Task<Result<JsonElement?>> SendRequestCoreAsync(string method, Action<Utf8JsonWriter>? writeParams, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_lifetime.IsCancellationRequested)
            return Error.Unavailable("A conexão com o servidor está fechada.", JsonRpcCodes.Disconnected);

        var id = Interlocked.Increment(ref _nextId);
        var pending = new PendingRequest(method);
        _pending[id] = pending;

        try
        {
            await WriteMessageAsync(writer =>
            {
                WriteHeader(writer, new JsonRpcId(id), method);
                if (writeParams is null)
                    return;

                writer.WritePropertyName("params");
                writeParams(writer);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
            _pending.TryRemove(id, out _);
            return Error.Unavailable($"Não foi possível enviar {method}: {exception.Message}", JsonRpcCodes.Disconnected);
        }

        await using (cancellationToken.Register(() => CancelPending(id)).ConfigureAwait(false))
        {
            return await pending.Completion.Task.ConfigureAwait(false);
        }
    }

    private void CancelPending(long id)
    {
        if (!_pending.TryRemove(id, out var pending))
            return;

        var requestId = new JsonRpcId(id);
        JsonRpcLog.RequestCancelled(_logger, pending.Method, requestId);
        pending.Completion.TrySetCanceled();
        _ = SendCancelAsync(requestId);
    }

    private async Task SendCancelAsync(JsonRpcId id)
    {
        try
        {
            await SendNotificationAsync(CancelRequestMethod, new CancelParams { Id = id }, JsonRpcJsonContext.Default.CancelParams, _lifetime.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
            JsonRpcLog.CancelSendFailed(_logger, exception, id);
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (await _reader.ReadAsync(_lifetime.Token).ConfigureAwait(false) is { } payload)
            {
                _trace.Received(payload);
                Dispatch(payload);
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            JsonRpcLog.ReadLoopFailed(_logger, exception);
        }
        finally
        {
            await _input.CompleteAsync().ConfigureAwait(false);
            await _lifetime.CancelAsync().ConfigureAwait(false);
            _notifications.Writer.TryComplete();
            FailAllPending();
        }
    }

    private void Dispatch(byte[] payload)
    {
        IncomingMessage? message;
        try
        {
            message = JsonSerializer.Deserialize(payload, JsonRpcJsonContext.Default.IncomingMessage);
        }
        catch (JsonException exception)
        {
            JsonRpcLog.InvalidMessage(_logger, exception);
            return;
        }

        switch (message)
        {
            case { IsResponse: true }:
                CompleteResponse(message);
                break;
            case { IsRequest: true }:
                _ = HandleServerRequestAsync(message);
                break;
            case { Method: CancelRequestMethod }:
                CancelIncoming(message);
                break;
            case { Method: not null }:
                _notifications.Writer.TryWrite(message);
                break;
        }
    }

    private void CompleteResponse(IncomingMessage message)
    {
        var id = message.Id!.Value;
        if (id.Number is not { } number || !_pending.TryRemove(number, out var pending))
        {
            JsonRpcLog.UnknownResponse(_logger, id);
            return;
        }

        if (message.Error is { } error)
            pending.Completion.TrySetResult(Error.Protocol(error.Message, JsonRpcCodes.FromErrorCode(error.Code)));
        else
            pending.Completion.TrySetResult(Result<JsonElement?>.Success(message.Result));
    }

    private void CancelIncoming(IncomingMessage message)
    {
        if (message.Params is not { } parameters)
            return;

        if (parameters.Deserialize(JsonRpcJsonContext.Default.CancelParams) is { } cancel)
            CancelIncoming(cancel.Id);
    }

    /// <summary>Cancela um request recebido que ainda está em andamento (o MCP avisa por outro método).</summary>
    public void CancelIncoming(JsonRpcId id)
    {
        if (_incoming.TryGetValue(id, out var source))
            source.Cancel();
    }

    private async Task HandleServerRequestAsync(IncomingMessage message)
    {
        var id = message.Id!.Value;
        var method = message.Method!;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _incoming[id] = source;

        RequestHandlerResult result;
        try
        {
            result = _requestHandlers.TryGetValue(method, out var handler)
                ? await handler(message.Params, source.Token).ConfigureAwait(false)
                : UnknownRequest(method);
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            result = RequestHandlerResult.Fail(JsonRpcErrorCodes.RequestCancelled, "Request cancelado.");
        }
        catch (Exception exception)
        {
            JsonRpcLog.HandlerFailed(_logger, exception, method);
            result = RequestHandlerResult.Fail(JsonRpcErrorCodes.InternalError, exception.Message);
        }
        finally
        {
            _incoming.TryRemove(id, out _);
        }

        if (_lifetime.IsCancellationRequested)
            return;

        try
        {
            await WriteMessageAsync(writer => WriteResponse(writer, id, result), _lifetime.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException or InvalidOperationException)
        {
            JsonRpcLog.HandlerFailed(_logger, exception, method);
        }
    }

    private RequestHandlerResult UnknownRequest(string method)
    {
        JsonRpcLog.UnknownServerRequest(_logger, method);
        return RequestHandlerResult.Fail(JsonRpcErrorCodes.MethodNotFound, $"Método não suportado pelo cliente: {method}");
    }

    private async Task ProcessNotificationsAsync()
    {
        await foreach (var message in _notifications.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (!_notificationHandlers.TryGetValue(message.Method!, out var handler))
            {
                JsonRpcLog.UnknownNotification(_logger, message.Method!);
                continue;
            }

            try
            {
                await handler(message.Params, _lifetime.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                JsonRpcLog.HandlerFailed(_logger, exception, message.Method!);
            }
        }
    }

    private static void WriteHeader(Utf8JsonWriter writer, JsonRpcId? id, string method)
    {
        writer.WriteString("jsonrpc"u8, "2.0"u8);
        if (id is { } value)
        {
            writer.WritePropertyName("id"u8);
            value.WriteTo(writer);
        }

        writer.WriteString("method"u8, method);
    }

    private static void WriteResponse(Utf8JsonWriter writer, JsonRpcId id, RequestHandlerResult result)
    {
        writer.WriteString("jsonrpc"u8, "2.0"u8);
        writer.WritePropertyName("id"u8);
        id.WriteTo(writer);

        if (result.Error is { } error)
        {
            writer.WritePropertyName("error"u8);
            JsonSerializer.Serialize(writer, error, JsonRpcJsonContext.Default.ResponseError);
            return;
        }

        writer.WritePropertyName("result"u8);
        writer.WriteRawValue(result.ResultJson.Span, skipInputValidation: true);
    }

    private async ValueTask WriteMessageAsync(Action<Utf8JsonWriter> writeBody, CancellationToken cancellationToken)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        await using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writeBody(writer);
            writer.WriteEndObject();
        }

        _trace.Sent(buffer.WrittenSpan);
        await _writer.WriteAsync(buffer.WrittenMemory, cancellationToken).ConfigureAwait(false);
    }

    private void FailAllPending()
    {
        foreach (var id in _pending.Keys)
        {
            if (_pending.TryRemove(id, out var pending))
                pending.Completion.TrySetResult(Error.Unavailable($"A conexão caiu antes da resposta de {pending.Method}.", JsonRpcCodes.Disconnected));
        }
    }

    private void EnsureNotStarted()
    {
        if (_readLoop is not null)
            throw new InvalidOperationException("A conexão JSON-RPC já foi iniciada.");
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;

        await _lifetime.CancelAsync().ConfigureAwait(false);
        await _writer.DisposeAsync().ConfigureAwait(false);
        if (_readLoop is not null)
            await _readLoop.ConfigureAwait(false);
        if (_notificationLoop is not null)
            await _notificationLoop.ConfigureAwait(false);

        _lifetime.Dispose();
    }

    private sealed class PendingRequest(string method)
    {
        public string Method { get; } = method;
        public TaskCompletionSource<Result<JsonElement?>> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}