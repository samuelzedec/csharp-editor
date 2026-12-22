using System.Text;

using Csharp.Editor.Testing.VSTest;

namespace Csharp.Editor.UnitTests.Testing;

public sealed class VSTestFramingTests
{
    [Theory(DisplayName = "Deve ler o que o BinaryWriter do vstest escreve, inclusive com tamanho de mais de um byte")]
    [Trait("Category", "Success")]
    [InlineData(10)]
    [InlineData(300)]
    [InlineData(70_000)]
    public async Task ReadAsync_BinaryWriterString_ShouldReturnSameText(int size)
    {
        // Arrange
        var text = $"{{\"Texto\":\"{new string('ç', size)}\"}}";
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            writer.Write(text);

        stream.Position = 0;

        // Act
        var read = await VSTestFraming.ReadAsync(stream, TestContext.Current.CancellationToken);

        // Assert
        read.ShouldBe(text);
    }

    [Fact(DisplayName = "Deve escrever no formato que o BinaryReader do vstest lê, uma mensagem depois da outra")]
    [Trait("Category", "Success")]
    public async Task WriteAsync_TwoMessages_ShouldBeReadableByBinaryReader()
    {
        // Arrange
        using var stream = new MemoryStream();
        var longText = new string('a', 200);

        // Act
        await VSTestFraming.WriteAsync(stream, "primeira", TestContext.Current.CancellationToken);
        await VSTestFraming.WriteAsync(stream, longText, TestContext.Current.CancellationToken);

        // Assert
        stream.Position = 0;
        using var reader = new BinaryReader(stream, Encoding.UTF8);
        (reader.ReadString(), reader.ReadString()).ShouldBe(("primeira", longText));
    }

    [Fact(DisplayName = "Deve devolver nulo quando a conexão fecha entre mensagens")]
    [Trait("Category", "Success")]
    public async Task ReadAsync_EndOfStream_ShouldReturnNull()
    {
        // Act
        var read = await VSTestFraming.ReadAsync(new MemoryStream(), TestContext.Current.CancellationToken);

        // Assert
        read.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve falhar quando a conexão fecha no meio de uma mensagem")]
    [Trait("Category", "Failed")]
    public async Task ReadAsync_TruncatedMessage_ShouldThrow()
    {
        // Arrange
        using var stream = new MemoryStream([10, (byte)'a', (byte)'b']);

        // Act & Assert
        await Should.ThrowAsync<EndOfStreamException>(() => VSTestFraming.ReadAsync(stream, TestContext.Current.CancellationToken));
    }
}