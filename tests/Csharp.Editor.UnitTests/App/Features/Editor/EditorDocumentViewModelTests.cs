using System.Text;

using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.UnitTests.App.Features.Editor;

public sealed class EditorDocumentViewModelTests
{
    private static EditorDocumentViewModel Create(string text, string name = "Order.cs") =>
        new(Path.Combine(Path.GetTempPath(), name), text, new UTF8Encoding(false));

    [Fact(DisplayName = "Deve gerar mudança incremental com posições do texto anterior e nova versão")]
    [Trait("Category", "Success")]
    public void Replace_Text_ShouldRaiseChangeWithOldPositions()
    {
        // Arrange
        var document = Create("var nmae = 1;\nConsole.WriteLine(nmae);");
        var batches = new List<(int Version, IReadOnlyList<TextChange> Changes)>();
        document.ChangesReady += (_, version, changes) => batches.Add((version, changes));

        // Act
        document.Document.Replace(32, 4, "name");

        // Assert
        var (version, changes) = batches.ShouldHaveSingleItem();
        version.ShouldBe(2);
        changes.ShouldHaveSingleItem().ShouldBe(new TextChange(new TextRange(new TextPosition(1, 18), new TextPosition(1, 22)), "name"));
    }

    [Fact(DisplayName = "Deve agrupar as mudanças de uma edição composta num único lote")]
    [Trait("Category", "Success")]
    public void UpdateGroup_MultipleChanges_ShouldRaiseSingleBatch()
    {
        // Arrange
        var document = Create("a\nb");
        var batches = new List<IReadOnlyList<TextChange>>();
        document.ChangesReady += (_, _, changes) => batches.Add(changes);

        // Act
        document.Document.BeginUpdate();
        document.Document.Insert(0, "  ");
        document.Document.Insert(5, "  ");
        document.Document.EndUpdate();

        // Assert
        batches.ShouldHaveSingleItem().Count.ShouldBe(2);
        document.Version.ShouldBe(2);
    }

    [Fact(DisplayName = "Deve marcar como alterado ao editar e limpar ao salvar ou desfazer")]
    [Trait("Category", "Success")]
    public void Edit_ThenSaveOrUndo_ShouldTrackDirty()
    {
        // Arrange
        var document = Create("abc");

        // Act
        document.Document.Insert(3, "d");
        var dirtyAfterEdit = document.IsDirty;
        document.Document.UndoStack.Undo();
        var dirtyAfterUndo = document.IsDirty;
        document.Document.Insert(0, "x");
        document.MarkSaved(document.Document.Text);

        // Assert
        dirtyAfterEdit.ShouldBeTrue();
        dirtyAfterUndo.ShouldBeFalse();
        document.IsDirty.ShouldBeFalse();
        document.DisplayTitle.ShouldBe("Order.cs");
    }

    [Theory(DisplayName = "Deve sincronizar só arquivos C# nesta fase")]
    [InlineData("Order.cs", "csharp")]
    [InlineData("Script.csx", "csharp")]
    [InlineData("appsettings.json", null)]
    [Trait("Category", "Success")]
    public void LanguageId_ByExtension_ShouldOnlyBeCSharp(string name, string? expected)
    {
        // Act
        var document = Create(string.Empty, name);

        // Assert
        document.LanguageId.ShouldBe(expected);
    }
}