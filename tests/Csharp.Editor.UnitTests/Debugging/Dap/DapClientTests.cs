using System.Text.Json;

using Csharp.Editor.Debugging.Dap;

namespace Csharp.Editor.UnitTests.Debugging.Dap;

public sealed class DapClientTests
{
    private static async Task<(FakeDebugAdapter Adapter, DapClient Client)> StartAsync(Func<FakeRequest, Task>? handler = null)
    {
        var adapter = new FakeDebugAdapter { Handler = handler };
        var client = new DapClient(adapter.FromAdapter, adapter.ToAdapter);
        client.Start();
        await Task.Yield();
        return (adapter, client);
    }

    [Fact(DisplayName = "Deve casar cada resposta com o pedido pelo request_seq, mesmo fora de ordem")]
    [Trait("Category", "Success")]
    public async Task RequestAsync_ResponsesOutOfOrder_ShouldMatchBySeq()
    {
        // Arrange
        List<FakeRequest> received = [];
        var both = new TaskCompletionSource();
        var (adapter, client) = await StartAsync(request =>
        {
            lock (received)
            {
                received.Add(request);
                if (received.Count == 2)
                    both.SetResult();
            }

            return Task.CompletedTask;
        });
        await using var _ = adapter;
        await using var __ = client;

        // Act
        var threads = client.RequestAsync("threads", null, TestContext.Current.CancellationToken);
        var scopes = client.RequestAsync("scopes", null, TestContext.Current.CancellationToken);
        await both.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await adapter.RespondAsync(received.Single(request => request.Command == "scopes"), """{"scopes":[]}""");
        await adapter.RespondAsync(received.Single(request => request.Command == "threads"), """{"threads":[{"id":1,"name":"Main"}]}""");

        // Assert
        (await threads).Value!.Value.GetProperty("threads")[0].GetProperty("name").GetString().ShouldBe("Main");
        (await scopes).Value!.Value.GetProperty("scopes").GetArrayLength().ShouldBe(0);
    }

    [Fact(DisplayName = "Deve transformar a recusa do adaptador em erro com a mensagem dele")]
    [Trait("Category", "Failed")]
    public async Task RequestAsync_Refused_ShouldReturnFailure()
    {
        // Arrange
        var (adapter, client) = await StartAsync();
        adapter.Refused.Add("evaluate");
        await using var _ = adapter;
        await using var __ = client;

        // Act
        var result = await client.RequestAsync("evaluate", null, TestContext.Current.CancellationToken);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(DapClient.RequestFailedCode);
        result.Error.Message.ShouldContain("recusado");
    }

    [Fact(DisplayName = "Deve entregar os eventos com nome e corpo")]
    [Trait("Category", "Success")]
    public async Task EventReceived_ShouldCarryNameAndBody()
    {
        // Arrange
        var (adapter, client) = await StartAsync();
        await using var _ = adapter;
        await using var __ = client;
        var received = new TaskCompletionSource<(string, JsonElement?)>();
        client.EventReceived += (name, body) => received.TrySetResult((name, body));

        // Act
        await adapter.SendEventAsync("output", """{"category":"stdout","output":"oi"}""");
        var (name, body) = await received.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        // Assert
        name.ShouldBe("output");
        body!.Value.GetProperty("output").GetString().ShouldBe("oi");
    }

    [Fact(DisplayName = "Deve ignorar mensagem inválida e continuar lendo")]
    [Trait("Category", "Failed")]
    public async Task Dispatch_InvalidMessage_ShouldKeepReading()
    {
        // Arrange
        var (adapter, client) = await StartAsync();
        await using var _ = adapter;
        await using var __ = client;
        var received = new TaskCompletionSource<string>();
        client.EventReceived += (name, _) => received.TrySetResult(name);

        // Act
        await adapter.SendRawAsync("{ isto não é json");
        await adapter.SendEventAsync("initialized");

        // Assert
        (await received.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)).ShouldBe("initialized");
    }

    [Fact(DisplayName = "Deve responder que não suporta um pedido reverso do adaptador")]
    [Trait("Category", "Failed")]
    public async Task ReverseRequest_ShouldBeAnsweredAsUnsupported()
    {
        // Arrange
        var (adapter, client) = await StartAsync();
        await using var _ = adapter;
        await using var __ = client;

        // Act
        await adapter.SendRawAsync("""{"seq":7,"type":"request","command":"runInTerminal","arguments":{}}""");
        var response = await adapter.WaitForAsync("response:runInTerminal");

        // Assert
        response.Seq.ShouldBe(7);
        ((bool)response.Arguments!["success"]!).ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve falhar os pedidos pendentes e avisar quando o adaptador fecha")]
    [Trait("Category", "Failed")]
    public async Task Close_PendingRequest_ShouldFailAndRaiseClosed()
    {
        // Arrange
        var (adapter, client) = await StartAsync(_ => Task.CompletedTask);
        await using var _ = adapter;
        await using var __ = client;
        var closed = new TaskCompletionSource();
        client.Closed += closed.SetResult;
        var pending = client.RequestAsync("threads", null, TestContext.Current.CancellationToken);
        await adapter.WaitForAsync("threads");

        // Act
        await adapter.CloseAsync();
        var result = await pending.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(DapClient.DisconnectedCode);
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        var after = await client.RequestAsync("threads", null, TestContext.Current.CancellationToken);
        after.IsFailure.ShouldBeTrue();
        after.Error.Code.ShouldBe(DapClient.DisconnectedCode);
    }
}