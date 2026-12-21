using AvaloniaEdit.Document;

using Csharp.Editor.App.Features.Editor;

namespace Csharp.Editor.UnitTests.App.Features.Editor;

public sealed class LineCommentTests
{
    private static readonly CommentSyntax Slashes = CommentSyntax.ForExtension(".cs")!;

    [Fact(DisplayName = "Deve comentar na menor indentação, pulando linhas em branco")]
    [Trait("Category", "Success")]
    public void Toggle_Uncommented_ShouldCommentAtMinIndent()
    {
        // Arrange
        var document = new TextDocument("    if (x)\n\n        y();\n");

        // Act
        LineComment.Toggle(document, 0, document.TextLength - 1, Slashes);

        // Assert
        document.Text.ShouldBe("    // if (x)\n\n    //     y();\n");
    }

    [Fact(DisplayName = "Deve descomentar quando todas as linhas já estão comentadas")]
    [Trait("Category", "Success")]
    public void Toggle_AllCommented_ShouldUncomment()
    {
        // Arrange
        var document = new TextDocument("    // if (x)\n    //     y();\n    //z();");

        // Act
        LineComment.Toggle(document, 0, document.TextLength, Slashes);

        // Assert
        document.Text.ShouldBe("    if (x)\n        y();\n    z();");
    }

    [Fact(DisplayName = "Deve comentar tudo quando só parte das linhas está comentada")]
    [Trait("Category", "Success")]
    public void Toggle_Mixed_ShouldComment()
    {
        // Arrange
        var document = new TextDocument("// a\nb");

        // Act
        LineComment.Toggle(document, 0, document.TextLength, Slashes);

        // Assert
        document.Text.ShouldBe("// // a\n// b");
    }

    [Fact(DisplayName = "Deve ignorar a última linha quando a seleção termina no início dela")]
    [Trait("Category", "Success")]
    public void Toggle_SelectionEndsAtLineStart_ShouldSkipLastLine()
    {
        // Arrange
        var document = new TextDocument("a\nb\n");

        // Act
        LineComment.Toggle(document, 0, 2, Slashes);

        // Assert
        document.Text.ShouldBe("// a\nb\n");
    }

    [Fact(DisplayName = "Deve comentar e descomentar XML com <!-- --> por linha")]
    [Trait("Category", "Success")]
    public void Toggle_Xml_ShouldWrapAndUnwrap()
    {
        // Arrange
        var document = new TextDocument("  <A />");
        var syntax = CommentSyntax.ForExtension(".csproj")!;

        // Act
        LineComment.Toggle(document, 0, 0, syntax);
        var commented = document.Text;
        LineComment.Toggle(document, 0, 0, syntax);

        // Assert
        commented.ShouldBe("  <!-- <A /> -->");
        document.Text.ShouldBe("  <A />");
    }

    [Fact(DisplayName = "Deve desfazer o comentário de várias linhas com um único desfazer")]
    [Trait("Category", "Success")]
    public void Toggle_MultipleLines_ShouldBeSingleUndoStep()
    {
        // Arrange
        var document = new TextDocument("a\nb\nc");

        // Act
        LineComment.Toggle(document, 0, document.TextLength, Slashes);
        document.UndoStack.Undo();

        // Assert
        document.Text.ShouldBe("a\nb\nc");
        document.UndoStack.CanUndo.ShouldBeFalse();
    }

    [Theory(DisplayName = "Deve ficar sem sintaxe para formatos sem comentário de linha")]
    [InlineData(".json")]
    [InlineData(".md")]
    [Trait("Category", "Failed")]
    public void ForExtension_NoLineComment_ShouldReturnNull(string extension) =>
        CommentSyntax.ForExtension(extension).ShouldBeNull();
}