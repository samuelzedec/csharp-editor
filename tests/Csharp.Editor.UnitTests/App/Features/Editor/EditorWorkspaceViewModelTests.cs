using System.Text;

using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Core.Language;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.UnitTests.Fakers;

using NSubstitute;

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

    [Fact(DisplayName = "Deve manter o arquivo aberto quando o gancho de fechar recusa")]
    [Trait("Category", "Failed")]
    public async Task CloseAsync_BeforeCloseRefuses_ShouldKeepTab()
    {
        // Arrange
        var workspace = new EditorWorkspaceViewModel(_sync);
        var document = await workspace.OpenAsync(Write("console.sql", "select 1"));
        workspace.BeforeClose = _ => Task.FromResult(false);

        // Act
        var closed = await workspace.CloseAsync(document);

        // Assert
        closed.ShouldBeFalse();
        workspace.Tabs.ShouldHaveSingleItem();
    }

    [Fact(DisplayName = "Deve pedir o completar de arquivos fora do C# à fonte do documento, com o deslocamento do cursor")]
    [Trait("Category", "Success")]
    public async Task CompletionAsync_DocumentCompletion_ShouldUseOffset()
    {
        // Arrange
        var workspace = new EditorWorkspaceViewModel(_sync);
        var document = (await workspace.OpenAsync(Write("console.sql", "select 1;\nselect c")))!;
        var source = Substitute.For<IDocumentCompletion>();
        source.Handles(document).Returns(true);
        var expected = new CompletionList([new CompletionEntry("cliente", CompletionKind.Class)], false);
        source.CompleteAsync(document, 18, true, Arg.Any<CancellationToken>()).Returns(expected);
        workspace.DocumentCompletion = source;

        // Act
        var result = await workspace.CompletionAsync(document, new TextPosition(1, 8), null, TestContext.Current.CancellationToken);

        // Assert
        result.Value.ShouldBe(expected);
        workspace.CanComplete(document).ShouldBeTrue();
    }

    public async ValueTask DisposeAsync()
    {
        await _sync.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }

    private sealed class FakeContentTab : ContentTab
    {
        public int ClosedCount { get; private set; }

        public override void Closed() => ClosedCount++;
    }

    [Fact(DisplayName = "Deve abrir a aba sem texto ao lado da ativa e deixar a aba de texto ativa nula")]
    [Trait("Category", "Success")]
    public async Task Show_ContentTab_ShouldInsertAfterActiveAndClearTextTab()
    {
        // Arrange
        var workspace = new EditorWorkspaceViewModel(_sync);
        var first = await workspace.OpenAsync(Write("First.cs", "class First {}"));
        var second = await workspace.OpenAsync(Write("Second.cs", "class Second {}"));
        workspace.ActiveTab = first;
        var tab = new FakeContentTab { Title = "cliente" };

        // Act
        workspace.Show(tab);

        // Assert
        workspace.Items.ShouldBe([first!, tab, second!]);
        workspace.Tabs.ShouldBe([first!, second!]);
        workspace.ActiveItem.ShouldBe(tab);
        workspace.ActiveTab.ShouldBeNull();
        workspace.ActiveOther.ShouldBe(tab);
        workspace.HasTabs.ShouldBeTrue();
        workspace.HasTextTab.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve ativar a aba existente com a mesma chave em vez de abrir outra")]
    [Trait("Category", "Success")]
    public void Show_SameKey_ShouldReuseTab()
    {
        // Arrange
        var workspace = new EditorWorkspaceViewModel(_sync);
        var tab = workspace.Show(new FakeContentTab { Title = "cliente" });
        workspace.Show(new FakeContentTab { Title = "pedido" });

        // Act
        var shown = workspace.Show(new FakeContentTab { Title = "cliente" }, existing => existing.Title == "cliente");

        // Assert
        shown.ShouldBe(tab);
        workspace.Items.Count.ShouldBe(2);
        workspace.ActiveItem.ShouldBe(tab);
    }

    [Fact(DisplayName = "Deve fechar a aba sem texto, avisar a aba e ativar a vizinha")]
    [Trait("Category", "Success")]
    public async Task CloseItemAsync_ContentTab_ShouldCloseAndActivateNeighbor()
    {
        // Arrange
        var workspace = new EditorWorkspaceViewModel(_sync);
        var document = await workspace.OpenAsync(Write("Order.cs", "class Order {}"));
        var tab = workspace.Show(new FakeContentTab { Title = "cliente" });

        // Act
        var closed = await workspace.CloseItemAsync(tab);

        // Assert
        closed.ShouldBeTrue();
        tab.ClosedCount.ShouldBe(1);
        workspace.Items.ShouldBe([document!]);
        workspace.ActiveTab.ShouldBe(document);
    }

    [Fact(DisplayName = "Deve manter a aba sem texto no lugar quando um arquivo antes dela fechar")]
    [Trait("Category", "Success")]
    public async Task CloseAsync_DocumentBeforeContentTab_ShouldKeepOrder()
    {
        // Arrange
        var workspace = new EditorWorkspaceViewModel(_sync);
        var first = await workspace.OpenAsync(Write("First.cs", "class First {}"));
        var tab = workspace.Show(new FakeContentTab { Title = "cliente" });
        var last = await workspace.OpenAsync(Write("Last.cs", "class Last {}"));

        // Act
        await workspace.CloseAsync(first);

        // Assert
        workspace.Items.ShouldBe([tab, last!]);
    }

    [Fact(DisplayName = "Deve fechar também as abas sem texto ao fechar tudo")]
    [Trait("Category", "Success")]
    public async Task ConfirmCloseAllAsync_WithContentTab_ShouldCloseEverything()
    {
        // Arrange
        var workspace = new EditorWorkspaceViewModel(_sync);
        await workspace.OpenAsync(Write("Order.cs", "class Order {}"));
        var tab = workspace.Show(new FakeContentTab { Title = "cliente" });

        // Act
        await workspace.ConfirmCloseAllAsync();

        // Assert
        workspace.Items.ShouldBeEmpty();
        workspace.ActiveItem.ShouldBeNull();
        tab.ClosedCount.ShouldBe(1);
    }
}