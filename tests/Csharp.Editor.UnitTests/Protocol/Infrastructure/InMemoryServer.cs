using System.IO.Pipelines;
using System.Text;
using System.Text.Json;

using Csharp.Editor.Protocol.JsonRpc;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.UnitTests.Protocol.Infrastructure;

internal sealed class InMemoryServer : IAsyncDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly Pipe _toClient = new();
    private readonly Pipe _toServer = new();
    private readonly MessageReader _reader;
    private readonly MessageWriter _writer;

    public JsonRpcConnection Client { get; }

    public InMemoryServer()
    {
        _reader = new MessageReader(_toServer.Reader);
        _writer = new MessageWriter(_toClient.Writer);
        Client = new JsonRpcConnection(_toClient.Reader, _toServer.Writer, NullLogger.Instance);
    }

    public async Task<JsonElement> ReceiveAsync(CancellationToken cancellationToken)
    {
        var payload = await _reader.ReadAsync(cancellationToken).AsTask().WaitAsync(Timeout, cancellationToken);
        payload.ShouldNotBeNull();
        using var document = JsonDocument.Parse(payload);
        return document.RootElement.Clone();
    }

    public ValueTask SendAsync(string json, CancellationToken cancellationToken) =>
        _writer.WriteAsync(Encoding.UTF8.GetBytes(json), cancellationToken);

    public Task DisconnectAsync() => _toClient.Writer.CompleteAsync().AsTask();

    public static Task<T> WithTimeout<T>(Task<T> task, CancellationToken cancellationToken) =>
        task.WaitAsync(Timeout, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await _writer.DisposeAsync();
    }
}