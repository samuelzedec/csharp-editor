using System.Text;

using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.UnitTests.Fakers;

namespace Csharp.Editor.UnitTests.App.Features.Editor;

public sealed class EditorWorkspaceViewModelTests : IAsyncDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"editor-{Guid.NewGuid():N}");
    private readonly DocumentSyncFeature _sync = new();

    public EditorWorkspaceViewModelTests() => Directory.CreateDirectory(_root);

    private string Write(string name, string content, Encoding? encoding = null)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, content, encoding ?? new UTF8Encoding(false));
        return path;
    }

    [Fact(DisplayName = "Deve abrir o arquivo numa aba e sincronizar o C# com o servidor")]
    [Trait("Category", "Success")]
    public async Task OpenAsync_CSharpFile_ShouldOpenTabAndSync()
    {
        // Arrange
        var path = Write("Order.cs", "class Order {}");
        var workspace = new EditorWorkspaceViewModel(_sync);

        // Act
        var document = await workspace.OpenAsync(path);
        await workspace.OpenAsync(path);
        var snapshot = await _sync.SnapshotAsync();

        // Assert
        workspace.Tabs.ShouldHaveSingleItem().ShouldBe(document);
        workspace.ActiveTab.ShouldBe(document);
        snapshot[DocumentUri.FromFilePath(path)].ShouldBe((1, "class Order {}"));
    }

    [Fact(DisplayName = "Deve trocar a aba de prévia pelo próximo arquivo aberto em prévia, na mesma posição")]
    [Trait("Category", "Success")]
    public async Task OpenAsync_PreviewTwice_ShouldReplacePreviewTab()
    {
        // Arrange
        var pinned = Write("Pinned.cs", "class Pinned {}");
        var first = Write("First.cs", "class First {}");
        var second = Write("Second.cs", "class Second {}");
        var workspace = new EditorWorkspaceViewModel(_sync);
        await workspace.OpenAsync(first, preview: true);
        await workspace.OpenAsync(pinned);

        // Act
        var document = await workspace.OpenAsync(second, preview: true);
        var snapshot = await _sync.SnapshotAsync();

        // Assert
        workspace.Tabs.Select(tab => tab.Title).ShouldBe(["Second.cs", "Pinned.cs"]);
        document!.IsPreview.ShouldBeTrue();
        workspace.ActiveTab.ShouldBe(document);
        snapshot.Keys.ShouldNotContain(DocumentUri.FromFilePath(first));
    }

    [Theory(DisplayName = "Deve fixar a aba de prévia ao editar ou ao abrir o arquivo sem prévia")]
    [Trait("Category", "Success")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OpenAsync_PreviewPinned_ShouldKeepTab(bool byEditing)
    {
        using var ui = new SingleThreadDispatcher();
        await ui.RunAsync(async () =>
        {
            // Arrange
            var first = Write("First.cs", "class First {}");
            var second = Write("Second.cs", "class Second {}");
            var workspace = new EditorWorkspaceViewModel(_sync);
            var preview = (await workspace.OpenAsync(first, preview: true))!;
            if (byEditing)
                preview.Document.Insert(0, "// ");
            else
                await workspace.OpenAsync(first);

            // Act
            await workspace.OpenAsync(second, preview: true);

            // Assert
            preview.IsPreview.ShouldBeFalse();
            workspace.Tabs.Select(tab => tab.Title).ShouldBe(["First.cs", "Second.cs"]);
        });
    }

    [Fact(DisplayName = "Não deve sincronizar arquivos que não são C#")]
    [Trait("Category", "Success")]
    public async Task OpenAsync_JsonFile_ShouldNotSync()
    {
        // Arrange
        var path = Write("appsettings.json", "{}");
        var workspace = new EditorWorkspaceViewModel(_sync);

        // Act
        await workspace.OpenAsync(path);

        // Assert
        workspace.Tabs.Count.ShouldBe(1);
        (await _sync.SnapshotAsync()).ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve recusar arquivo binário com aviso")]
    [Trait("Category", "Failed")]
    public async Task OpenAsync_BinaryFile_ShouldShowNotice()
    {
        // Arrange
        var path = Path.Combine(_root, "lib.dll");
        await File.WriteAllBytesAsync(path, [0x4D, 0x5A, 0x00, 0x00, 0x01], TestContext.Current.CancellationToken);
        var workspace = new EditorWorkspaceViewModel(_sync);

        // Act
        var document = await workspace.OpenAsync(path);

        // Assert
        document.ShouldBeNull();
        workspace.Tabs.ShouldBeEmpty();
        workspace.Notice.ShouldNotBeNull();
    }

    [Fact(DisplayName = "Deve salvar mantendo a codificação com BOM do arquivo original")]
    [Trait("Category", "Success")]
    public async Task SaveAsync_FileWithBom_ShouldKeepEncoding()
    {
        // Arrange
        var path = Write("Order.cs", "class Order {}", new UTF8Encoding(true));
        var workspace = new EditorWorkspaceViewModel(_sync);
        await workspace.OpenAsync(path);

        // Act
        var saved = await workspace.SaveAsync();

        // Assert
        saved.ShouldBeTrue();
        var bytes = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        bytes.Take(3).ShouldBe(new byte[] { 0xEF, 0xBB, 0xBF });
        Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).ShouldBe("class Order {}");
    }

    [Fact(DisplayName = "Deve fechar a aba, ativar a vizinha e avisar o servidor")]
    [Trait("Category", "Success")]
    public async Task CloseAsync_ActiveTab_ShouldActivateNeighborAndSyncClose()
    {
        // Arrange
        var first = Write("A.cs", "class A {}");
        var second = Write("B.cs", "class B {}");
        var workspace = new EditorWorkspaceViewModel(_sync);
        await workspace.OpenAsync(first);
        await workspace.OpenAsync(second);

        // Act
        var closed = await workspace.CloseAsync();
        var snapshot = await _sync.SnapshotAsync();

        // Assert
        closed.ShouldBeTrue();
        workspace.ActiveTab!.Title.ShouldBe("A.cs");
        snapshot.Keys.ShouldBe([DocumentUri.FromFilePath(first)]);
    }

    public async ValueTask DisposeAsync()
    {
        await _sync.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }
}