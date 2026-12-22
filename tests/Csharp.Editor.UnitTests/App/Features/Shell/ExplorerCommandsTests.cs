using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Explorer;
using Csharp.Editor.UnitTests.Fakers;

using MainWindowViewModel = Csharp.Editor.App.Features.Shell.MainWindowViewModel;

namespace Csharp.Editor.UnitTests.App.Features.Shell;

public sealed class ExplorerCommandsTests : IDisposable
{
    private readonly SingleThreadDispatcher _ui = new();

    private static async Task<(ShellHarness Harness, MainWindowViewModel Shell)> OpenAsync()
    {
        var harness = new ShellHarness();
        var shell = harness.CreateViewModel();
        await shell.OpenAsync(harness.Solution);
        await shell.Explorer.SetModeAsync(ExplorerMode.FileSystem);
        return (harness, shell);
    }

    private static FileTreeNode Node(MainWindowViewModel shell, string name) => shell.Explorer.Nodes.First(node => node.Name == name);

    [Fact(DisplayName = "Deve abrir o arquivo do explorer em prévia com um clique e trocar a prévia no clique seguinte")]
    [Trait("Category", "Success")]
    public async Task Click_TwoFiles_ShouldReuseThePreviewTab()
    {
        // Arrange
        var (harness, shell) = await OpenAsync();
        await using var _ = harness;
        harness.CreateFile("Order.cs");
        harness.CreateFile("Customer.cs");
        await shell.Explorer.RefreshAsync();

        // Act
        await shell.Explorer.OnClickedAsync(Node(shell, "Order.cs"));
        await WaitUntilAsync(() => shell.Editor.Tabs.Count == 1);
        await shell.Explorer.OnClickedAsync(Node(shell, "Customer.cs"));
        await WaitUntilAsync(() => shell.Editor.ActiveTab?.Title == "Customer.cs");

        // Assert
        shell.Editor.Tabs.ShouldHaveSingleItem().IsPreview.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve pedir confirmação, mandar para a Lixeira e fechar a aba do arquivo")]
    [Trait("Category", "Success")]
    public async Task Trash_OpenFile_ShouldConfirmAndCloseTab()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var (harness, shell) = await OpenAsync();
            await using var _ = harness;
            var path = harness.CreateFile("Order.cs");
            await shell.Explorer.RefreshAsync();
            var document = (await shell.Editor.OpenAsync(path))!;
            document.Document.Insert(0, "// ");
            shell.Explorer.SelectedNode = Node(shell, "Order.cs");

            // Act
            await harness.Commands.ExecuteAsync(CommandIds.ExplorerTrash);

            // Assert
            harness.Dialogs.Confirmations.ShouldHaveSingleItem().ShouldBe("Mover Order.cs para a Lixeira? As alterações não salvas em Order.cs serão perdidas.");
            harness.Trash.Trashed.ShouldBe([path]);
            shell.Editor.Tabs.ShouldNotContain(document);
        });
    }

    [Fact(DisplayName = "Não deve mexer no arquivo quando a confirmação for cancelada")]
    [Trait("Category", "Failed")]
    public async Task Trash_Cancelled_ShouldKeepFile()
    {
        // Arrange
        var (harness, shell) = await OpenAsync();
        await using var _ = harness;
        var path = harness.CreateFile("Order.cs");
        await shell.Explorer.RefreshAsync();
        shell.Explorer.SelectedNode = Node(shell, "Order.cs");
        harness.Dialogs.ConfirmChoice = false;

        // Act
        await harness.Commands.ExecuteAsync(CommandIds.ExplorerTrash);

        // Assert
        harness.Trash.Trashed.ShouldBeEmpty();
        File.Exists(path).ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve levar para o novo caminho as abas dos arquivos dentro da pasta renomeada, sem perder a edição")]
    [Trait("Category", "Success")]
    public async Task Rename_FolderWithOpenFile_ShouldMoveTab()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var (harness, shell) = await OpenAsync();
            await using var _ = harness;
            var path = harness.CreateFile(Path.Combine("Models", "Order.cs"));
            await shell.Explorer.RefreshAsync();
            var document = (await shell.Editor.OpenAsync(path))!;
            document.Document.Insert(0, "// ");
            shell.Explorer.SelectedNode = Node(shell, "Models");
            await harness.Commands.ExecuteAsync(CommandIds.ExplorerRename);
            shell.Explorer.Editing!.EditText = "Domain";

            // Act
            await harness.Commands.ExecuteAsync(CommandIds.ExplorerEditConfirm);

            // Assert
            var moved = shell.Editor.Tabs.ShouldHaveSingleItem();
            moved.FilePath.ShouldBe(Path.Combine(harness.Root, "Domain", "Order.cs"));
            moved.IsDirty.ShouldBeTrue();
            moved.Document.Text.ShouldStartWith("// ");
        });
    }

    [Theory(DisplayName = "Deve copiar o caminho absoluto ou relativo do item selecionado")]
    [Trait("Category", "Success")]
    [InlineData(CommandIds.ExplorerCopyPath, false)]
    [InlineData(CommandIds.ExplorerCopyRelativePath, true)]
    public async Task CopyPath_SelectedFile_ShouldWriteClipboard(string command, bool relative)
    {
        // Arrange
        var (harness, shell) = await OpenAsync();
        await using var _ = harness;
        var path = harness.CreateFile("Order.cs");
        await shell.Explorer.RefreshAsync();
        shell.Explorer.SelectedNode = Node(shell, "Order.cs");

        // Act
        await harness.Commands.ExecuteAsync(command);

        // Assert
        harness.Clipboard.Text.ShouldBe(relative ? "Order.cs" : path);
    }

    [Fact(DisplayName = "Deve liberar renomear e Lixeira só com um arquivo ou pasta selecionado")]
    [Trait("Category", "Success")]
    public async Task Availability_Selection_ShouldFollowSelectedNode()
    {
        // Arrange
        var (harness, shell) = await OpenAsync();
        await using var _ = harness;
        harness.CreateFile("Order.cs");
        await shell.Explorer.RefreshAsync();
        var rename = harness.Commands.Command(CommandIds.ExplorerRename);
        var trash = harness.Commands.Command(CommandIds.ExplorerTrash);
        var before = (rename.CanExecute(null), trash.CanExecute(null));

        // Act
        shell.Explorer.SelectedNode = Node(shell, "Order.cs");

        // Assert
        before.ShouldBe((false, false));
        rename.CanExecute(null).ShouldBeTrue();
        trash.CanExecute(null).ShouldBeTrue();
    }

    public void Dispose() => _ui.Dispose();

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!condition())
            await Task.Delay(10, timeout.Token);
    }
}