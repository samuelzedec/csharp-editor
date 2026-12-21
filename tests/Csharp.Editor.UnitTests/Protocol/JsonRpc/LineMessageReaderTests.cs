using System.IO.Pipelines;
using System.Text;

using Csharp.Editor.Protocol.JsonRpc;

namespace Csharp.Editor.UnitTests.Protocol.JsonRpc;

public sealed class LineMessageReaderTests
{
    [Fact(DisplayName = "Deve ler uma mensagem por linha, pulando linhas vazias e o CR do Windows")]
    [Trait("Category", "Success")]
    public async Task ReadAsync_ManyLines_ShouldReturnEachMessage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var pipe = new Pipe();
        var reader = new LineMessageReader(pipe.Reader);
        await pipe.Writer.WriteAsync("{\"a\":1}\r\n\n{\"b\":2}\n{\"c\":3}"u8.ToArray(), cancellationToken);
        await pipe.Writer.CompleteAsync();

        // Act
        var first = await reader.ReadAsync(cancellationToken);
        var second = await reader.ReadAsync(cancellationToken);
        var third = await reader.ReadAsync(cancellationToken);
        var end = await reader.ReadAsync(cancellationToken);

        // Assert
        new[] { first!, second!, third! }.Select(Encoding.UTF8.GetString).ShouldBe(["{\"a\":1}", "{\"b\":2}", "{\"c\":3}"]);
        end.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve montar a linha quando ela chegar em partes")]
    [Trait("Category", "Success")]
    public async Task ReadAsync_PartialLine_ShouldAssembleMessage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var pipe = new Pipe();
        var reader = new LineMessageReader(pipe.Reader);
        var line = Encoding.UTF8.GetBytes(new Faker("pt_BR").Lorem.Paragraph());

        // Act
        await pipe.Writer.WriteAsync(line.AsMemory(0, 5), cancellationToken);
        var pending = reader.ReadAsync(cancellationToken).AsTask();
        await pipe.Writer.WriteAsync((byte[])[.. line[5..], (byte)'\n'], cancellationToken);

        // Assert
        (await pending).ShouldBe(line);
    }
}