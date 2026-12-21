using System.Text.Json;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Protocol.JsonRpc;
using Csharp.Editor.UnitTests.Protocol.Infrastructure;

namespace Csharp.Editor.UnitTests.Protocol.JsonRpc;

public sealed class JsonRpcConnectionTests
{
    private static Task<Result<EchoResult?>> SendEchoAsync(JsonRpcConnection client, string text, CancellationToken cancellationToken) =>
        client.SendRequestAsync("test/echo", new EchoParams { Text = text }, TestJsonContext.Default.EchoParams, TestJsonContext.Default.EchoResult, cancellationToken);

    [Fact(DisplayName = "Deve entregar cada resposta ao request certo quando chegarem fora de ordem")]
    [Trait("Category", "Success")]
    public async Task SendRequestAsync_ResponsesOutOfOrder_ShouldCorrelateById()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var faker = new Faker();
        await using var server = new InMemoryServer();
        server.Client.Start();
        var (firstText, secondText) = (faker.Lorem.Word(), faker.Lorem.Word());

        // Act
        var first = SendEchoAsync(server.Client, firstText, cancellationToken);
        var firstId = (await server.ReceiveAsync(cancellationToken)).GetProperty("id").GetInt64();
        var second = SendEchoAsync(server.Client, secondText, cancellationToken);
        var secondId = (await server.ReceiveAsync(cancellationToken)).GetProperty("id").GetInt64();
        await server.SendAsync($$$"""{"jsonrpc":"2.0","id":{{{secondId}}},"result":{"text":"{{{secondText}}}"}}""", cancellationToken);
        await server.SendAsync($$$"""{"jsonrpc":"2.0","id":{{{firstId}}},"result":{"text":"{{{firstText}}}"}}""", cancellationToken);

        // Assert
        (await InMemoryServer.WithTimeout(first, cancellationToken)).Value!.Text.ShouldBe(firstText);
        (await InMemoryServer.WithTimeout(second, cancellationToken)).Value!.Text.ShouldBe(secondText);
    }

    [Fact(DisplayName = "Deve enviar o request com jsonrpc, id, método e parâmetros")]
    [Trait("Category", "Success")]
    public async Task SendRequestAsync_Request_ShouldWriteEnvelope()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var text = new Faker().Lorem.Sentence();
        await using var server = new InMemoryServer();
        server.Client.Start();

        // Act
        _ = SendEchoAsync(server.Client, text, cancellationToken);
        var request = await server.ReceiveAsync(cancellationToken);

        // Assert
        request.GetProperty("jsonrpc").GetString().ShouldBe("2.0");
        request.GetProperty("method").GetString().ShouldBe("test/echo");
        request.GetProperty("id").ValueKind.ShouldBe(JsonValueKind.Number);
        request.GetProperty("params").GetProperty("text").GetString().ShouldBe(text);
    }

    [Fact(DisplayName = "Deve retornar erro de protocolo com o código quando o servidor responder com erro")]
    [Trait("Category", "Failed")]
    public async Task SendRequestAsync_ErrorResponse_ShouldReturnProtocolError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var message = new Faker().Lorem.Sentence();
        await using var server = new InMemoryServer();
        server.Client.Start();

        // Act
        var pending = SendEchoAsync(server.Client, message, cancellationToken);
        var id = (await server.ReceiveAsync(cancellationToken)).GetProperty("id").GetInt64();
        await server.SendAsync($$$"""{"jsonrpc":"2.0","id":{{{id}}},"error":{"code":-32603,"message":"{{{message}}}"}}""", cancellationToken);
        var result = await InMemoryServer.WithTimeout(pending, cancellationToken);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Type.ShouldBe(ErrorType.Protocol);
        result.Error.Code.ShouldBe(JsonRpcCodes.FromErrorCode(JsonRpcErrorCodes.InternalError));
        result.Error.Message.ShouldBe(message);
    }

    [Fact(DisplayName = "Deve enviar $/cancelRequest e cancelar a task quando o token for cancelado")]
    [Trait("Category", "Failed")]
    public async Task SendRequestAsync_TokenCancelled_ShouldSendCancelRequestAndThrow()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var server = new InMemoryServer();
        server.Client.Start();
        using var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        // Act
        var pending = SendEchoAsync(server.Client, new Faker().Lorem.Word(), requestCancellation.Token);
        var id = (await server.ReceiveAsync(cancellationToken)).GetProperty("id").GetInt64();
        await requestCancellation.CancelAsync();
        var cancel = await server.ReceiveAsync(cancellationToken);

        // Assert
        await Should.ThrowAsync<OperationCanceledException>(() => pending);
        cancel.GetProperty("method").GetString().ShouldBe("$/cancelRequest");
        cancel.GetProperty("params").GetProperty("id").GetInt64().ShouldBe(id);
    }

    [Fact(DisplayName = "Deve ignorar a resposta que chegar depois do cancelamento")]
    [Trait("Category", "Failed")]
    public async Task SendRequestAsync_ResponseAfterCancel_ShouldBeDiscarded()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var text = new Faker().Lorem.Word();
        await using var server = new InMemoryServer();
        server.Client.Start();
        using var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var cancelled = SendEchoAsync(server.Client, text, requestCancellation.Token);
        var cancelledId = (await server.ReceiveAsync(cancellationToken)).GetProperty("id").GetInt64();
        await requestCancellation.CancelAsync();
        await server.ReceiveAsync(cancellationToken);

        // Act
        await server.SendAsync($$$"""{"jsonrpc":"2.0","id":{{{cancelledId}}},"result":{"text":"{{{text}}}"}}""", cancellationToken);
        var next = SendEchoAsync(server.Client, text, cancellationToken);
        var nextId = (await server.ReceiveAsync(cancellationToken)).GetProperty("id").GetInt64();
        await server.SendAsync($$$"""{"jsonrpc":"2.0","id":{{{nextId}}},"result":{"text":"{{{text}}}"}}""", cancellationToken);

        // Assert
        await Should.ThrowAsync<OperationCanceledException>(() => cancelled);
        (await InMemoryServer.WithTimeout(next, cancellationToken)).IsSuccess.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve lançar cancelamento sem enviar nada quando o token já estiver cancelado")]
    [Trait("Category", "Failed")]
    public async Task SendRequestAsync_AlreadyCancelled_ShouldThrowWithoutSending()
    {
        // Arrange
        await using var server = new InMemoryServer();
        server.Client.Start();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        // Act & Assert
        await Should.ThrowAsync<OperationCanceledException>(() => SendEchoAsync(server.Client, new Faker().Lorem.Word(), cancelled.Token));
    }

    [Fact(DisplayName = "Deve responder MethodNotFound quando o servidor enviar request desconhecido")]
    [Trait("Category", "Failed")]
    public async Task ServerRequest_UnknownMethod_ShouldRespondMethodNotFound()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var server = new InMemoryServer();
        server.Client.Start();

        // Act
        await server.SendAsync("""{"jsonrpc":"2.0","id":"srv-1","method":"workspace/_unknown","params":{}}""", cancellationToken);
        var response = await server.ReceiveAsync(cancellationToken);

        // Assert
        response.GetProperty("id").GetString().ShouldBe("srv-1");
        response.GetProperty("error").GetProperty("code").GetInt32().ShouldBe(JsonRpcErrorCodes.MethodNotFound);
    }

    [Fact(DisplayName = "Deve responder com o resultado do handler quando o servidor enviar request conhecido")]
    [Trait("Category", "Success")]
    public async Task ServerRequest_KnownMethod_ShouldRespondWithHandlerResult()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var text = new Faker().Lorem.Word();
        await using var server = new InMemoryServer();
        server.Client.AddRequestHandler(
            "test/echo",
            TestJsonContext.Default.EchoParams,
            TestJsonContext.Default.EchoResult,
            (parameters, _) => ValueTask.FromResult(new EchoResult { Text = parameters!.Text.ToUpperInvariant() }));
        server.Client.Start();

        // Act
        await server.SendAsync($$$"""{"jsonrpc":"2.0","id":7,"method":"test/echo","params":{"text":"{{{text}}}"}}""", cancellationToken);
        var response = await server.ReceiveAsync(cancellationToken);

        // Assert
        response.GetProperty("id").GetInt64().ShouldBe(7);
        response.GetProperty("result").GetProperty("text").GetString().ShouldBe(text.ToUpperInvariant());
    }

    [Fact(DisplayName = "Deve responder InternalError quando o handler do request lançar exceção")]
    [Trait("Category", "Failed")]
    public async Task ServerRequest_HandlerThrows_ShouldRespondInternalError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var server = new InMemoryServer();
        server.Client.AddRequestHandler("test/fail", (_, _) => throw new InvalidOperationException(new Faker().Lorem.Sentence()));
        server.Client.Start();

        // Act
        await server.SendAsync("""{"jsonrpc":"2.0","id":3,"method":"test/fail"}""", cancellationToken);
        var response = await server.ReceiveAsync(cancellationToken);

        // Assert
        response.GetProperty("error").GetProperty("code").GetInt32().ShouldBe(JsonRpcErrorCodes.InternalError);
    }

    [Fact(DisplayName = "Deve cancelar o handler e responder RequestCancelled quando o servidor cancelar o request")]
    [Trait("Category", "Failed")]
    public async Task ServerRequest_CancelledByServer_ShouldRespondRequestCancelled()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new InMemoryServer();
        server.Client.AddRequestHandler("test/slow", async (_, token) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return RequestHandlerResult.Null;
        });
        server.Client.Start();

        // Act
        await server.SendAsync("""{"jsonrpc":"2.0","id":9,"method":"test/slow"}""", cancellationToken);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        await server.SendAsync("""{"jsonrpc":"2.0","method":"$/cancelRequest","params":{"id":9}}""", cancellationToken);
        var response = await server.ReceiveAsync(cancellationToken);

        // Assert
        response.GetProperty("id").GetInt64().ShouldBe(9);
        response.GetProperty("error").GetProperty("code").GetInt32().ShouldBe(JsonRpcErrorCodes.RequestCancelled);
    }

    [Fact(DisplayName = "Deve entregar as notificações na ordem em que chegaram")]
    [Trait("Category", "Success")]
    public async Task Notifications_Several_ShouldBeHandledInOrder()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var words = new Faker().Lorem.Words(20);
        var received = new List<string>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new InMemoryServer();
        server.Client.AddNotificationHandler("test/note", TestJsonContext.Default.EchoParams, async (parameters, _) =>
        {
            await Task.Yield();
            received.Add(parameters!.Text);
            if (received.Count == words.Length)
                done.SetResult();
        });
        server.Client.Start();

        // Act
        foreach (var word in words)
            await server.SendAsync($$$"""{"jsonrpc":"2.0","method":"test/note","params":{"text":"{{{word}}}"}}""", cancellationToken);
        await done.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        // Assert
        received.ShouldBe(words);
    }

    [Fact(DisplayName = "Deve falhar os requests pendentes como indisponível quando a conexão cair")]
    [Trait("Category", "Failed")]
    public async Task SendRequestAsync_ServerDisconnects_ShouldReturnUnavailable()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var server = new InMemoryServer();
        server.Client.Start();
        var pending = SendEchoAsync(server.Client, new Faker().Lorem.Word(), cancellationToken);
        await server.ReceiveAsync(cancellationToken);

        // Act
        await server.DisconnectAsync();
        var result = await InMemoryServer.WithTimeout(pending, cancellationToken);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Type.ShouldBe(ErrorType.Unavailable);
        result.Error.Code.ShouldBe(JsonRpcCodes.Disconnected);
    }

    [Fact(DisplayName = "Deve retornar indisponível sem enviar quando a conexão já tiver caído")]
    [Trait("Category", "Failed")]
    public async Task SendRequestAsync_AfterDisconnect_ShouldReturnUnavailable()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var server = new InMemoryServer();
        server.Client.Start();
        await server.DisconnectAsync();
        await server.Client.Completion.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        // Act
        var result = await SendEchoAsync(server.Client, new Faker().Lorem.Word(), cancellationToken);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(JsonRpcCodes.Disconnected);
    }
}