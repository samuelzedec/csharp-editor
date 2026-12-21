using Csharp.Editor.Core.Editing;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.UnitTests.Core.Editing;

public sealed class TextEditsTests
{
    private static TextChange Edit(int line, int start, int end, string text) =>
        new(new TextRange(new TextPosition(line, start), new TextPosition(line, end)), text);

    [Fact(DisplayName = "Deve aplicar várias edições na mesma linha relativas ao texto original")]
    [Trait("Category", "Success")]
    public void Apply_SeveralEditsOnSameLine_ShouldUseOriginalPositions()
    {
        // Arrange
        var text = new DocumentText("var x=1;var y=2;");

        // Act
        var result = TextEdits.Apply(text, [Edit(0, 13, 14, " = "), Edit(0, 5, 6, " = "), Edit(0, 8, 8, " ")]);

        // Assert
        result.Value.ShouldBe("var x = 1; var y = 2;");
    }

    [Fact(DisplayName = "Deve manter a ordem da lista para inserções na mesma posição")]
    [Trait("Category", "Success")]
    public void Apply_InsertionsAtSamePosition_ShouldKeepListOrder()
    {
        // Act
        var result = TextEdits.Apply(new DocumentText("ab"), [Edit(0, 1, 1, "1"), Edit(0, 1, 1, "2")]);

        // Assert
        result.Value.ShouldBe("a12b");
    }

    [Fact(DisplayName = "Deve preservar CRLF ao editar entre linhas")]
    [Trait("Category", "Success")]
    public void Apply_CrLfText_ShouldKeepLineEndings()
    {
        // Act
        var result = TextEdits.Apply(new DocumentText("a\r\nb\r\nc"), [new TextChange(new TextRange(new TextPosition(1, 0), new TextPosition(1, 1)), "B")]);

        // Assert
        result.Value.ShouldBe("a\r\nB\r\nc");
    }

    [Fact(DisplayName = "Deve recusar edições sobrepostas")]
    [Trait("Category", "Failed")]
    public void Apply_OverlappingEdits_ShouldFail()
    {
        // Act
        var result = TextEdits.Apply(new DocumentText("abcdef"), [Edit(0, 0, 3, "x"), Edit(0, 2, 4, "y")]);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(TextEdits.OverlappingCode);
    }
}