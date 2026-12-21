using System.Text.Json;

using Csharp.Editor.Protocol.Lsp.Client;
using Csharp.Editor.Protocol.Lsp.Messages;
using Csharp.Editor.UnitTests.Protocol.Infrastructure;

namespace Csharp.Editor.UnitTests.Protocol.Lsp;

public sealed class DefaultServerRequestHandlersTests
{
    [Theory(DisplayName = "Deve responder null aos requests de registro, progresso e mensagem")]
    [InlineData(DefaultServerRequestHandlers.RegisterCapability, """{"registrations":[]}""")]
    [InlineData(DefaultServerRequestHandlers.UnregisterCapability, """{"unregisterations":[]}""")]
    [InlineData(DefaultServerRequestHandlers.WorkDoneProgressCreate, """{"token":"abc"}""")]
    [InlineData(DefaultServerRequestHandlers.ShowMessageRequest, """{"type":1,"message":"x","actions":[]}""")]
    [InlineData(DefaultServerRequestHandlers.DiagnosticRefresh, "null")]
    [Trait("Category", "Success")]
    public async Task Handle_KnownRequest_ShouldRespondNull(string method, string parameters)
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var server = new InMemoryServer();
        DefaultServerRequestHandlers.Register(server.Client);
        server.Client.Start();

        // Act
        await server.SendAsync($$$"""{"jsonrpc":"2.0","id":1,"method":"{{{method}}}","params":{{{parameters}}}}""", cancellationToken);
        var response = await server.ReceiveAsync(cancellationToken);

        // Assert
        response.TryGetProperty("error", out _).ShouldBeFalse();
        response.GetProperty("result").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact(DisplayName = "Deve responder um null por item pedido em workspace/configuration")]
    [Trait("Category", "Success")]
    public async Task Handle_WorkspaceConfiguration_ShouldRespondOneNullPerItem()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var count = new Faker().Random.Int(1, 8);
        var items = string.Join(',', Enumerable.Range(0, count).Select(i => $$$"""{"section":"csharp|s{{{i}}}"}"""));
        await using var server = new InMemoryServer();
        DefaultServerRequestHandlers.Register(server.Client);
        server.Client.Start();

        // Act
        await server.SendAsync($$$"""{"jsonrpc":"2.0","id":2,"method":"workspace/configuration","params":{"items":[{{{items}}}]}}""", cancellationToken);
        var response = await server.ReceiveAsync(cancellationToken);

        // Assert
        var result = response.GetProperty("result");
        result.GetArrayLength().ShouldBe(count);
        result.EnumerateArray().ShouldAllBe(item => item.ValueKind == JsonValueKind.Null);
    }

    [Fact(DisplayName = "Deve repassar os registros dinâmicos de capability ao callback")]
    [Trait("Category", "Success")]
    public async Task Handle_RegisterCapability_ShouldInvokeCallback()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var received = new TaskCompletionSource<RegistrationParams>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new InMemoryServer();
        DefaultServerRequestHandlers.Register(server.Client, received.SetResult);
        server.Client.Start();

        // Act
        await server.SendAsync("""{"jsonrpc":"2.0","id":3,"method":"client/registerCapability","params":{"registrations":[{"id":"r1","method":"textDocument/diagnostic"}]}}""", cancellationToken);
        await server.ReceiveAsync(cancellationToken);
        var registration = await received.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        // Assert
        registration.Registrations.ShouldHaveSingleItem().Method.ShouldBe("textDocument/diagnostic");
    }
}