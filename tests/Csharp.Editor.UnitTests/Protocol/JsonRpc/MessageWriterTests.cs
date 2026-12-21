using System.IO.Pipelines;
using System.Text;

using Csharp.Editor.Protocol.JsonRpc;

namespace Csharp.Editor.UnitTests.Protocol.JsonRpc;

public sealed class MessageWriterTests
{
    [Fact(DisplayName = "Deve usar o tamanho em bytes UTF-8 no Content-Length")]
    [Trait("Category", "Success")]
    public async Task WriteAsync_MultiByteContent_ShouldUseByteLength()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var pipe = new Pipe();
        var writer = new MessageWriter(pipe.Writer);
        var payload = Encoding.UTF8.GetBytes($$$"""{"text":"ação {{{new Faker().Lorem.Word()}}} ✓"}""");

        // Act
        await writer.WriteAsync(payload, cancellationToken);
        var message = await new MessageReader(pipe.Reader).ReadAsync(cancellationToken);

        // Assert
        message.ShouldBe(payload);
    }
}