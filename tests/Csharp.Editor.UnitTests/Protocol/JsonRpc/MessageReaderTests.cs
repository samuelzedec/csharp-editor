using System.IO.Pipelines;
using System.Text;

using Csharp.Editor.Protocol.JsonRpc;

namespace Csharp.Editor.UnitTests.Protocol.JsonRpc;

public sealed class MessageReaderTests
{
    private static byte[] Frame(string json)
    {
        var payload = Encoding.UTF8.GetBytes(json);
        return [.. Encoding.ASCII.GetBytes($"Content-Length: {payload.Length}\r\n\r\n"), .. payload];
    }

    private static string Notification(Faker faker) =>
        $$$"""{"jsonrpc":"2.0","method":"{{{faker.Hacker.Verb()}}}","params":{"text":"{{{faker.Lorem.Sentence()}}}"}}""";

    [Fact(DisplayName = "Deve montar a mensagem quando o conteúdo chegar em partes")]
    [Trait("Category", "Success")]
    public async Task ReadAsync_PartialContent_ShouldAssembleMessage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var pipe = new Pipe();
        var reader = new MessageReader(pipe.Reader);
        var json = Notification(new Faker());
        var frame = Frame(json);

        // Act
        await pipe.Writer.WriteAsync(frame.AsMemory(0, frame.Length - 10), cancellationToken);
        var pending = reader.ReadAsync(cancellationToken).AsTask();
        await pipe.Writer.WriteAsync(frame.AsMemory(frame.Length - 10), cancellationToken);
        var message = await pending;

        // Assert
        Encoding.UTF8.GetString(message!).ShouldBe(json);
    }

    [Fact(DisplayName = "Deve montar a mensagem quando o cabeçalho chegar em partes")]
    [Trait("Category", "Success")]
    public async Task ReadAsync_SplitHeader_ShouldAssembleMessage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var pipe = new Pipe();
        var reader = new MessageReader(pipe.Reader);
        var json = Notification(new Faker());
        var frame = Frame(json);

        // Act
        await pipe.Writer.WriteAsync(frame.AsMemory(0, 7), cancellationToken);
        var pending = reader.ReadAsync(cancellationToken).AsTask();
        await pipe.Writer.WriteAsync(frame.AsMemory(7), cancellationToken);
        var message = await pending;

        // Assert
        Encoding.UTF8.GetString(message!).ShouldBe(json);
    }

    [Fact(DisplayName = "Deve ler duas mensagens quando chegarem no mesmo buffer")]
    [Trait("Category", "Success")]
    public async Task ReadAsync_TwoMessagesInOneBuffer_ShouldReturnBoth()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var faker = new Faker();
        var pipe = new Pipe();
        var reader = new MessageReader(pipe.Reader);
        var (first, second) = (Notification(faker), Notification(faker));
        await pipe.Writer.WriteAsync((byte[])[.. Frame(first), .. Frame(second)], cancellationToken);

        // Act
        var firstMessage = await reader.ReadAsync(cancellationToken);
        var secondMessage = await reader.ReadAsync(cancellationToken);

        // Assert
        Encoding.UTF8.GetString(firstMessage!).ShouldBe(first);
        Encoding.UTF8.GetString(secondMessage!).ShouldBe(second);
    }

    [Fact(DisplayName = "Deve aceitar cabeçalhos extras e nome em qualquer caixa")]
    [Trait("Category", "Success")]
    public async Task ReadAsync_ExtraHeadersAndLowercaseName_ShouldReadMessage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var pipe = new Pipe();
        var reader = new MessageReader(pipe.Reader);
        var json = Notification(new Faker());
        var payload = Encoding.UTF8.GetBytes(json);
        var header = $"content-length: {payload.Length}\r\nContent-Type: application/vscode-jsonrpc; charset=utf-8\r\n\r\n";
        await pipe.Writer.WriteAsync((byte[])[.. Encoding.ASCII.GetBytes(header), .. payload], cancellationToken);

        // Act
        var message = await reader.ReadAsync(cancellationToken);

        // Assert
        Encoding.UTF8.GetString(message!).ShouldBe(json);
    }

    [Fact(DisplayName = "Deve retornar nulo quando o fluxo terminar entre mensagens")]
    [Trait("Category", "Success")]
    public async Task ReadAsync_CompletedStream_ShouldReturnNull()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var pipe = new Pipe();
        var reader = new MessageReader(pipe.Reader);
        await pipe.Writer.CompleteAsync();

        // Act
        var message = await reader.ReadAsync(cancellationToken);

        // Assert
        message.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve falhar quando o fluxo terminar no meio de uma mensagem")]
    [Trait("Category", "Failed")]
    public async Task ReadAsync_StreamEndsMidMessage_ShouldThrow()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var pipe = new Pipe();
        var reader = new MessageReader(pipe.Reader);
        var frame = Frame(Notification(new Faker()));
        await pipe.Writer.WriteAsync(frame.AsMemory(0, frame.Length - 3), cancellationToken);
        await pipe.Writer.CompleteAsync();

        // Act & Assert
        await Should.ThrowAsync<InvalidDataException>(() => reader.ReadAsync(cancellationToken).AsTask());
    }

    [Fact(DisplayName = "Deve falhar quando a mensagem não tiver Content-Length")]
    [Trait("Category", "Failed")]
    public async Task ReadAsync_MissingContentLength_ShouldThrow()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var pipe = new Pipe();
        var reader = new MessageReader(pipe.Reader);
        await pipe.Writer.WriteAsync(Encoding.ASCII.GetBytes("Content-Type: application/json\r\n\r\n{}"), cancellationToken);

        // Act & Assert
        await Should.ThrowAsync<InvalidDataException>(() => reader.ReadAsync(cancellationToken).AsTask());
    }
}