using Csharp.Editor.Core.Text;

namespace Csharp.Editor.UnitTests.Core.Text;

public sealed class DocumentTextTests
{
    private static TextChange Change(int startLine, int startCharacter, int endLine, int endCharacter, string text) =>
        new(new TextRange(new TextPosition(startLine, startCharacter), new TextPosition(endLine, endCharacter)), text);

    [Theory(DisplayName = "Deve converter posição em deslocamento com qualquer quebra de linha")]
    [InlineData("ab\ncd", 1, 1, 4)]
    [InlineData("ab\r\ncd", 1, 1, 5)]
    [InlineData("ab\rcd", 1, 0, 3)]
    [InlineData("ab\ncd", 0, 99, 2)]
    [InlineData("ab\ncd", 9, 0, 5)]
    [Trait("Category", "Success")]
    public void ToOffset_Position_ShouldMatchContent(string content, int line, int character, int expected)
    {
        // Arrange
        var text = new DocumentText(content);

        // Act
        var offset = text.ToOffset(new TextPosition(line, character));

        // Assert
        offset.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve converter deslocamento de volta em posição")]
    [Trait("Category", "Success")]
    public void ToPosition_Offset_ShouldRoundTrip()
    {
        // Arrange
        var text = new DocumentText("class A\r\n{\n}\n");

        // Act
        var position = text.ToPosition(10);

        // Assert
        position.ShouldBe(new TextPosition(1, 1));
        text.ToOffset(position).ShouldBe(10);
        text.LineCount.ShouldBe(4);
    }

    [Fact(DisplayName = "Deve aplicar inserção, remoção e troca em sequência como no LSP")]
    [Trait("Category", "Success")]
    public void Apply_SequentialChanges_ShouldProduceExpectedText()
    {
        // Arrange
        var text = new DocumentText("var nmae = 1;\nConsole.WriteLine(nmae);\n");

        // Act
        var result = text.Apply(
        [
            Change(0, 4, 0, 8, "name"),
            Change(1, 18, 1, 22, "name"),
            Change(2, 0, 2, 0, "// fim\n"),
            Change(0, 0, 0, 4, string.Empty),
        ]);

        // Assert
        result.Content.ShouldBe("name = 1;\nConsole.WriteLine(name);\n// fim\n");
    }

    [Fact(DisplayName = "Deve tratar inserção de várias linhas no meio do documento")]
    [Trait("Category", "Success")]
    public void Apply_MultilineInsert_ShouldUpdateLines()
    {
        // Arrange
        var text = new DocumentText("a\nd");

        // Act
        var result = text.Apply(Change(0, 1, 0, 1, "\nb\nc"));

        // Assert
        result.Content.ShouldBe("a\nb\nc\nd");
        result.LineCount.ShouldBe(4);
    }
}