using System.Text;

using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Core.Editing;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.UnitTests.Fakers;

namespace Csharp.Editor.UnitTests.App.Features.Editor;

public sealed class WorkspaceEditApplierTests : IAsyncDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"workspace-edit-{Guid.NewGuid():N}");
    private readonly DocumentSyncFeature _sync = new();
    private readonly SingleThreadDispatcher _ui = new();
    private readonly EditorWorkspaceViewModel _workspace;
    private readonly WorkspaceEditApplier _applier;

    public WorkspaceEditApplierTests()
    {
        Directory.CreateDirectory(_directory);
        _workspace = new EditorWorkspaceViewModel(_sync);
        _applier = new WorkspaceEditApplier(_workspace, _ui);
    }

    private string File(string name, string text)
    {
        var path = Path.Combine(_directory, name);
        System.IO.File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    private static TextChange Edit(int line, int start, int end, string text) =>
        new(new TextRange(new TextPosition(line, start), new TextPosition(line, end)), text);

    private static DocumentEdits EditsFor(string path, int? version, params TextChange[] edits) =>
        new(DocumentUri.FromFilePath(path), version, edits);

    [Fact(DisplayName = "Deve editar a aba aberta no buffer num único desfazer, sem gravar no disco")]
    [Trait("Category", "Success")]
    public async Task ApplyAsync_OpenFile_ShouldEditBufferWithSingleUndo()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var path = File("A.cs", "var x=1;");
            var tab = (await _workspace.OpenAsync(path))!;

            // Act
            var result = await _applier.ApplyAsync(new WorkspaceChange([EditsFor(path, tab.Version, Edit(0, 5, 6, " = "), Edit(0, 0, 3, "int"))]), TestContext.Current.CancellationToken);
            var edited = tab.Document.Text;
            tab.Document.UndoStack.Undo();

            // Assert
            result.IsSuccess.ShouldBeTrue();
            edited.ShouldBe("int x = 1;");
            tab.Document.Text.ShouldBe("var x=1;");
            (await System.IO.File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)).ShouldBe("var x=1;");
        });
    }

    [Fact(DisplayName = "Deve gravar no disco o arquivo fechado, preservando CRLF e BOM")]
    [Trait("Category", "Success")]
    public async Task ApplyAsync_ClosedFile_ShouldWriteToDisk()
    {
        // Arrange
        var path = Path.Combine(_directory, "B.cs");
        await System.IO.File.WriteAllTextAsync(path, "a\r\nb\r\n", new UTF8Encoding(true), TestContext.Current.CancellationToken);

        // Act
        var result = await _applier.ApplyAsync(new WorkspaceChange([EditsFor(path, null, Edit(1, 0, 1, "B"))]), TestContext.Current.CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        var bytes = await System.IO.File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        bytes.Take(3).ShouldBe(new UTF8Encoding(true).GetPreamble());
        Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).ShouldBe("a\r\nB\r\n");
    }

    [Fact(DisplayName = "Deve recusar tudo, sem mudar nada, quando a versão da aba não bate")]
    [Trait("Category", "Failed")]
    public async Task ApplyAsync_VersionMismatch_ShouldChangeNothing()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var open = File("A.cs", "aaa");
            var closed = File("B.cs", "bbb");
            var tab = (await _workspace.OpenAsync(open))!;

            // Act
            var result = await _applier.ApplyAsync(new WorkspaceChange([
                EditsFor(closed, null, Edit(0, 0, 3, "BBB")),
                EditsFor(open, tab.Version + 5, Edit(0, 0, 3, "AAA")),
            ]), TestContext.Current.CancellationToken);

            // Assert
            result.IsFailure.ShouldBeTrue();
            result.Error.Code.ShouldBe(WorkspaceEditApplier.VersionMismatchCode);
            tab.Document.Text.ShouldBe("aaa");
            (await System.IO.File.ReadAllTextAsync(closed, TestContext.Current.CancellationToken)).ShouldBe("bbb");
        });
    }

    [Fact(DisplayName = "Deve criar arquivo e depois preencher com a edição seguinte")]
    [Trait("Category", "Success")]
    public async Task ApplyAsync_CreateThenEdit_ShouldWriteNewFile()
    {
        // Arrange
        var path = Path.Combine(_directory, "Novo", "C.cs");

        // Act
        var result = await _applier.ApplyAsync(new WorkspaceChange([
            new CreateFileOperation(DocumentUri.FromFilePath(path)),
            EditsFor(path, null, Edit(0, 0, 0, "class C;")),
        ]), TestContext.Current.CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        (await System.IO.File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)).ShouldBe("class C;");
    }

    [Fact(DisplayName = "Deve recusar criar um arquivo que já existe")]
    [Trait("Category", "Failed")]
    public async Task ApplyAsync_CreateExisting_ShouldFail()
    {
        // Arrange
        var path = File("A.cs", "aaa");

        // Act
        var result = await _applier.ApplyAsync(new WorkspaceChange([new CreateFileOperation(DocumentUri.FromFilePath(path))]), TestContext.Current.CancellationToken);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(WorkspaceEditApplier.FileConflictCode);
        (await System.IO.File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)).ShouldBe("aaa");
    }

    [Fact(DisplayName = "Deve renomear arquivo aberto e mover a aba mantendo alterações não salvas")]
    [Trait("Category", "Success")]
    public async Task ApplyAsync_RenameOpenFile_ShouldMoveTab()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var from = File("Old.cs", "class Old;");
            var to = Path.Combine(_directory, "New.cs");
            var tab = (await _workspace.OpenAsync(from))!;
            tab.Document.Insert(0, "// x\n");

            // Act
            var result = await _applier.ApplyAsync(new WorkspaceChange([new RenameFileOperation(DocumentUri.FromFilePath(from), DocumentUri.FromFilePath(to))]), TestContext.Current.CancellationToken);

            // Assert
            result.IsSuccess.ShouldBeTrue();
            System.IO.File.Exists(from).ShouldBeFalse();
            (await System.IO.File.ReadAllTextAsync(to, TestContext.Current.CancellationToken)).ShouldBe("class Old;");
            var moved = _workspace.Tabs.ShouldHaveSingleItem();
            moved.FilePath.ShouldBe(to);
            moved.Document.Text.ShouldBe("// x\nclass Old;");
            moved.IsDirty.ShouldBeTrue();
            _workspace.ActiveTab.ShouldBe(moved);
        });
    }

    public async ValueTask DisposeAsync()
    {
        _ui.Dispose();
        await _sync.DisposeAsync();
        Directory.Delete(_directory, recursive: true);
    }
}