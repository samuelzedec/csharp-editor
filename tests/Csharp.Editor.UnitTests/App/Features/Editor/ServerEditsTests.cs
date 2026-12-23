using AvaloniaEdit.Document;

using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Core.Language;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.UnitTests.App.Features.Editor;

public sealed class ServerEditsTests
{
    private static TextRange At(int line, int start, int end) => new(new TextPosition(line, start), new TextPosition(line, end));

    [Fact(DisplayName = "Deve trocar o s aceito por summary e pôr o cursor onde o servidor indicou")]
    [Trait("Category", "Success")]
    public void ApplyAccepted_DocCommentTag_ShouldReplaceAndMoveCaret()
    {
        // Arrange
        var document = new TextDocument("class A\n{\n    /// <s\n}");
        var inserted = document.Text.IndexOf("<s", StringComparison.Ordinal) + 1;
        var edit = new TextEditAtCaret(At(2, 9, 10), "summary", false, inserted + "summary".Length);

        // Act
        var caret = ServerEdits.ApplyAccepted(document, edit, inserted, inserted + 1);

        // Assert
        document.Text.ShouldBe("class A\n{\n    /// <summary\n}");
        caret.ShouldBe(inserted + "summary".Length);
    }

    [Fact(DisplayName = "Deve trocar até o fim do que foi inserido quando se digitou mais com a lista aberta")]
    [Trait("Category", "Success")]
    public void ApplyAccepted_TypedMoreBeforeAccepting_ShouldReplaceWholeWord()
    {
        // Arrange: o servidor viu "<s"; o usuário digitou "su" e aceitou, o item inseriu "s"
        var document = new TextDocument("/// <s");
        var edit = new TextEditAtCaret(At(0, 5, 6), "summary", false, null);

        // Act
        var caret = ServerEdits.ApplyAccepted(document, edit, 5, 6);

        // Assert
        document.Text.ShouldBe("/// <summary");
        caret.ShouldBe(12);
    }

    [Fact(DisplayName = "Deve inserir o modelo do comentário de documentação com o cursor dentro do summary")]
    [Trait("Category", "Success")]
    public void Apply_AutoInsertSnippet_ShouldExpandAndPlaceCaret()
    {
        // Arrange
        var document = new TextDocument("    ///\n    void M() { }");
        var edit = new TextEditAtCaret(At(0, 7, 7), " <summary>\n    /// $0\n    /// </summary>", true);

        // Act
        var caret = ServerEdits.Apply(document, edit);

        // Assert
        document.Text.ShouldBe("    /// <summary>\n    /// \n    /// </summary>\n    void M() { }");
        caret.ShouldBe(document.Text.IndexOf("/// \n", StringComparison.Ordinal) + 4);
    }

    [Fact(DisplayName = "Deve limitar posição fora do documento ao aplicar")]
    [Trait("Category", "Failed")]
    public void Apply_PositionOutOfRange_ShouldClamp()
    {
        // Arrange
        var document = new TextDocument("abc");
        var edit = new TextEditAtCaret(At(9, 99, 99), "d", false);

        // Act
        var caret = ServerEdits.Apply(document, edit);

        // Assert
        document.Text.ShouldBe("abcd");
        caret.ShouldBe(4);
    }
}