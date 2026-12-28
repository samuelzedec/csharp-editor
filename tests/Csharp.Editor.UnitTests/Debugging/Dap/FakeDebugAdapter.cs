using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Debugging.Adapter;
using Csharp.Editor.Protocol.JsonRpc;

namespace Csharp.Editor.UnitTests.Debugging.Dap;

/// <summary>Pedido que chegou ao adaptador falso.</summary>
internal sealed record FakeRequest(int Seq, string Command, JsonNode? Arguments);

/// <summary>
/// Adaptador DAP em memória. Por padrão responde com sucesso e manda o <c>initialized</c> logo depois do
/// <c>initialize</c> (como o SharpDbg) ou depois do <c>launch</c> (como o netcoredbg).
/// </summary>
internal sealed class FakeDebugAdapter : IDebugAdapterConnection, IDebugAdapterLauncher
{
    private readonly Pipe _toClient = new();
    private readonly Pipe _fromClient = new();
    private readonly MessageWriter _writer;
    private readonly List<FakeRequest> _requests = [];
    private readonly Task _loop;
    private int _seq = 1000;

    public FakeDebugAdapter()
    {
        _writer = new MessageWriter(_toClient.Writer);
        _loop = Task.Run(LoopAsync);
    }

    public Stream FromAdapter => _toClient.Reader.AsStream();

    public Stream ToAdapter => _fromClient.Writer.AsStream();

    public bool InitializedAfterLaunch { get; init; }

    /// <summary>Capacidades devolvidas no <c>initialize</c>.</summary>
    public string Capabilities { get; init; } = """{"supportsConfigurationDoneRequest":true,"supportsConditionalBreakpoints":true,"supportsExceptionInfoRequest":true,"exceptionBreakpointFilters":[{"filter":"all","label":"Todas"},{"filter":"user-unhandled","label":"Não tratadas"}]}""";

    /// <summary>Corpo por comando; o que não está aqui responde sem corpo.</summary>
    public Dictionary<string, string> Bodies { get; } = [];

    /// <summary>Comandos que o adaptador recusa.</summary>
    public HashSet<string> Refused { get; } = [];

    /// <summary>Quando definido, decide sozinho o que fazer com cada pedido (sem resposta automática).</summary>
    public Func<FakeRequest, Task>? Handler { get; set; }

    public bool Disposed { get; private set; }

    public IReadOnlyList<FakeRequest> Requests
    {
        get
        {
            lock (_requests)
                return [.. _requests];
        }
    }

    public IReadOnlyList<string> Commands => [.. Requests.Select(request => request.Command)];

    public Task<Result<IDebugAdapterConnection>> StartAsync(CancellationToken cancellationToken) =>
        Task.FromResult<Result<IDebugAdapterConnection>>(this);

    public Task RespondAsync(FakeRequest request, string? body = null, bool success = true, string? message = null)
    {
        var response = new JsonObject
        {
            ["seq"] = Interlocked.Increment(ref _seq),
            ["type"] = "response",
            ["request_seq"] = request.Seq,
            ["command"] = request.Command,
            ["success"] = success,
        };
        if (message is not null)
            response["message"] = message;

        if (body is not null)
            response["body"] = JsonNode.Parse(body);

        return SendAsync(response);
    }

    public Task SendEventAsync(string name, string? body = null)
    {
        var message = new JsonObject { ["seq"] = Interlocked.Increment(ref _seq), ["type"] = "event", ["event"] = name };
        if (body is not null)
            message["body"] = JsonNode.Parse(body);

        return SendAsync(message);
    }

    /// <summary>Manda um texto qualquer como mensagem (para testar mensagens inválidas).</summary>
    public async Task SendRawAsync(string json) => await _writer.WriteAsync(Encoding.UTF8.GetBytes(json), CancellationToken.None);

    public Task SendAsync(JsonObject message) => SendRawAsync(message.ToJsonString());

    /// <summary>Fecha o fluxo do adaptador para o cliente, como se o processo tivesse saído.</summary>
    public Task CloseAsync() => _toClient.Writer.CompleteAsync().AsTask();

    public async Task<FakeRequest> WaitForAsync(string command)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            if (Requests.LastOrDefault(request => request.Command == command) is { } found)
                return found;

            await Task.Delay(10, timeout.Token);
        }
    }

    private async Task LoopAsync()
    {
        var reader = new MessageReader(_fromClient.Reader);
        try
        {
            while (await reader.ReadAsync(CancellationToken.None) is { } payload)
            {
                var message = JsonNode.Parse(payload)!.AsObject();
                if ((string?)message["type"] != "request")
                {
                    lock (_requests)
                        _requests.Add(new FakeRequest((int)message["request_seq"]!, "response:" + (string?)message["command"], message.DeepClone()));
                    continue;
                }

                var request = new FakeRequest((int)message["seq"]!, (string)message["command"]!, message["arguments"]?.DeepClone());
                lock (_requests)
                    _requests.Add(request);

                if (Handler is { } handler)
                    await handler(request);
                else
                    await ReplyAsync(request);
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or JsonException)
        {
        }
    }

    private async Task ReplyAsync(FakeRequest request)
    {
        if (Refused.Contains(request.Command))
        {
            await RespondAsync(request, success: false, message: "recusado");
            return;
        }

        switch (request.Command)
        {
            case "initialize":
                await RespondAsync(request, Capabilities);
                if (!InitializedAfterLaunch)
                    await SendEventAsync("initialized");
                break;
            case "launch" or "attach" when InitializedAfterLaunch:
                await SendEventAsync("initialized");
                await RespondAsync(request, Bodies.GetValueOrDefault(request.Command));
                break;
            case "disconnect":
                await RespondAsync(request);
                await SendEventAsync("exited", """{"exitCode":0}""");
                await SendEventAsync("terminated");
                break;
            default:
                await RespondAsync(request, Bodies.GetValueOrDefault(request.Command));
                break;
        }
    }

    public async ValueTask DisposeAsync()
    {
        Disposed = true;
        await _fromClient.Writer.CompleteAsync();
        await _toClient.Writer.CompleteAsync();
        await _loop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }
}