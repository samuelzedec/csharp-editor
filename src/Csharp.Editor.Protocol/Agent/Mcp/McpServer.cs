using System.Buffers;
using System.IO.Pipes;
using System.Text.Json;

using Csharp.Editor.Protocol.JsonRpc;
using Csharp.Editor.Protocol.Tracing;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.Protocol.Agent.Mcp;

/// <summary>
/// Servidor MCP da IDE num named pipe restrito ao usuário atual. Cada processo do Claude Code conecta
/// pela <see cref="AgentBridge"/>; um processo novo (conversa retomada) é só outra conexão.
/// </summary>
public sealed class McpServer(IReadOnlyList<IMcpTool> tools, ILoggerFactory loggerFactory) : IAsyncDisposable
{
    public const string Name = "csharp-editor";
    private const string FallbackProtocolVersion = "2025-11-25";

    private readonly ILogger _logger = loggerFactory.CreateLogger<McpServer>();
    private readonly CancellationTokenSource _lifetime = new();
    private Task _acceptLoop = Task.CompletedTask;
    private int _started;
    private int _disposed;

    public string PipeName { get; } = AgentBridge.CreatePipeName();

    public IReadOnlyList<IMcpTool> Tools => tools;

    /// <summary>Começa a aceitar conexões; chamadas seguintes não fazem nada.</summary>
    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1)
            return;

        var first = CreatePipe();
        _acceptLoop = Task.Run(() => AcceptAsync(first));
    }

    private NamedPipeServerStream CreatePipe() =>
        new(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private async Task AcceptAsync(NamedPipeServerStream pipe)
    {
        try
        {
            while (true)
            {
                await pipe.WaitForConnectionAsync(_lifetime.Token).ConfigureAwait(false);
                _ = ServeAsync(pipe);
                pipe = CreatePipe();
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            AgentLog.AcceptFailed(_logger, exception);
        }
        finally
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Atende uma conexão até ela cair; ferramentas em andamento são canceladas junto.</summary>
    internal async Task ServeAsync(Stream stream, IProtocolTrace? trace = null)
    {
        await using (stream.ConfigureAwait(false))
        {
            var connection = JsonRpcConnection.FromStreams(stream, stream, loggerFactory.CreateLogger<JsonRpcConnection>(), trace, MessageFraming.Lines);
            await using (connection.ConfigureAwait(false))
            {
                Configure(connection);
                connection.Start();
                try
                {
                    await connection.Completion.WaitAsync(_lifetime.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
                {
                }
            }
        }
    }

    private void Configure(JsonRpcConnection connection)
    {
        connection.AddRequestHandler("initialize", (parameters, _) => ValueTask.FromResult(Write(writer =>
        {
            writer.WriteString("protocolVersion", parameters?.String("protocolVersion") ?? FallbackProtocolVersion);
            writer.WriteStartObject("capabilities");
            writer.WriteStartObject("tools");
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteStartObject("serverInfo");
            writer.WriteString("name", Name);
            writer.WriteString("version", "1.0.0");
            writer.WriteEndObject();
        })));

        connection.AddRequestHandler("ping", (_, _) => ValueTask.FromResult(Write(_ => { })));
        connection.AddRequestHandler("tools/list", (_, _) => ValueTask.FromResult(Write(WriteTools)));
        connection.AddRequestHandler("tools/call", async (parameters, cancellationToken) => await CallAsync(parameters ?? default, cancellationToken).ConfigureAwait(false));
        connection.AddNotificationHandler("notifications/initialized", (_, _) => ValueTask.CompletedTask);
        connection.AddNotificationHandler("notifications/cancelled", (parameters, _) =>
        {
            if (parameters is { ValueKind: JsonValueKind.Object } element && element.TryGetProperty("requestId", out var id))
                connection.CancelIncoming(id.Deserialize(JsonRpcJsonContext.Default.JsonRpcId));

            return ValueTask.CompletedTask;
        });
    }

    private void WriteTools(Utf8JsonWriter writer)
    {
        writer.WriteStartArray("tools");
        foreach (var tool in tools)
        {
            writer.WriteStartObject();
            writer.WriteString("name", tool.Name);
            writer.WriteString("description", tool.Description);
            writer.WritePropertyName("inputSchema");
            using (var schema = JsonDocument.Parse(tool.InputSchema))
                schema.RootElement.WriteTo(writer);

            if (tool.IsReadOnly)
            {
                writer.WriteStartObject("annotations");
                writer.WriteBoolean("readOnlyHint", true);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private async Task<RequestHandlerResult> CallAsync(JsonElement parameters, CancellationToken cancellationToken)
    {
        var name = parameters.String("name");
        if (tools.FirstOrDefault(tool => tool.Name == name) is not { } tool)
            return RequestHandlerResult.Fail(JsonRpcErrorCodes.InvalidParams, $"Ferramenta desconhecida: {name}");

        McpToolResult result;
        try
        {
            result = await tool.CallAsync(parameters.Object("arguments") ?? default, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            AgentLog.ToolFailed(_logger, exception, tool.Name);
            result = new McpToolResult($"Falha na IDE: {exception.Message}", IsError: true);
        }

        return Write(writer =>
        {
            writer.WriteStartArray("content");
            writer.WriteStartObject();
            writer.WriteString("type", "text");
            writer.WriteString("text", result.Text);
            writer.WriteEndObject();
            writer.WriteEndArray();
            if (result.IsError)
                writer.WriteBoolean("isError", true);
        });
    }

    private static RequestHandlerResult Write(Action<Utf8JsonWriter> writeBody)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writeBody(writer);
            writer.WriteEndObject();
        }

        return RequestHandlerResult.FromJson(buffer.WrittenMemory);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;

        await _lifetime.CancelAsync().ConfigureAwait(false);
        await _acceptLoop.ConfigureAwait(false);
        _lifetime.Dispose();
    }
}