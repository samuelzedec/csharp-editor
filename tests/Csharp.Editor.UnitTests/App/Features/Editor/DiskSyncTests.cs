using System.Text;

using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.UnitTests.Fakers;

namespace Csharp.Editor.UnitTests.App.Features.Editor;

/// <summary>Arquivo alterado por fora (Claude, hook, comando) com a aba aberta.</summary>
public sealed class DiskSyncTests : IAsyncDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"disk-{Guid.NewGuid():N}.txt");
    private readonly SingleThreadDispatcher _ui = new();
    private readonly DocumentSyncFeature _sync = new();

    private CancellationToken Token => TestContext.Current.CancellationToken;

    private static EditorDocumentViewModel Tab(string text) => new("/A.cs", text, new UTF8Encoding(false));

    [Fact(DisplayName = "Deve trazer o texto do disco sem deixar a aba suja e sem mover o cursor antes da mudança")]
    [Trait("Category", "Success")]
    public async Task ReconcileWithDiskAsync_CleanTab_ShouldFollowDisk()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await File.WriteAllTextAsync(_file, "um\r\ndois\r\ntrês\r\n", Token);
            var editor = new EditorWorkspaceViewModel(_sync);
            var tab = (await editor.OpenAsync(_file))!;
            var anchor = tab.Document.CreateAnchor(1);
            await File.WriteAllTextAsync(_file, "um\r\nDOIS\r\ntrês\r\n", Token);

            // Act
            await editor.ReconcileWithDiskAsync();

            // Assert
            (tab.Document.Text, tab.IsDirty, tab.HasDiskConflict, anchor.Offset).ShouldBe(("um\r\nDOIS\r\ntrês\r\n", false, false, 1));
        });
    }

    [Fact(DisplayName = "Não deve sobrescrever alteração não salva: a aba avisa do conflito")]
    [Trait("Category", "Failed")]
    public void ApplyDiskText_DirtyTab_ShouldKeepBufferAndWarn()
    {
        // Arrange
        var tab = Tab("base");
        tab.Document.Insert(0, "minha ");

        // Act
        tab.ApplyDiskText("disco");

        // Assert
        (tab.Document.Text, tab.HasDiskConflict).ShouldBe(("minha base", true));
    }

    [Theory(DisplayName = "Deve resolver o conflito com o texto escolhido")]
    [Trait("Category", "Success")]
    [InlineData(true, "disco", false)]
    [InlineData(false, "minha base", true)]
    public void ResolveDiskConflict_Choice_ShouldApplyIt(bool useDisk, string expected, bool isDirty)
    {
        // Arrange
        var tab = Tab("base");
        tab.Document.Insert(0, "minha ");
        tab.ApplyDiskText("disco");

        // Act
        tab.ResolveDiskConflict(useDisk);

        // Assert
        (tab.Document.Text, tab.IsDirty, tab.HasDiskConflict).ShouldBe((expected, isDirty, false));
    }

    [Fact(DisplayName = "Não deve partir CRLF nem caractere composto ao trocar só o trecho alterado")]
    [Trait("Category", "Success")]
    public void ApplyDiskText_SharedHalves_ShouldKeepTextValid()
    {
        // Arrange
        var tab = Tab("a\r\nx 😀 fim");

        // Act
        tab.ApplyDiskText("a\nx 😁 fim");

        // Assert
        tab.Document.Text.ShouldBe("a\nx 😁 fim");
        tab.Document.LineCount.ShouldBe(2);
    }

    public async ValueTask DisposeAsync()
    {
        _ui.Dispose();
        await _sync.DisposeAsync();
        File.Delete(_file);
    }
}