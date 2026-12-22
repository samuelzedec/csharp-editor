using Csharp.Editor.App.Features.Explorer;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Protocol.Roslyn;

namespace Csharp.Editor.UnitTests.App.Features.Explorer;

public sealed class ExplorerFileActionsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"explorer-actions-{Guid.NewGuid():N}");
    private readonly FakeFileTrash _trash = new();

    public ExplorerFileActionsTests() => Directory.CreateDirectory(_root);

    private string Touch(params string[] relative)
    {
        var path = Path.Combine([_root, .. relative]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Empty);
        return path;
    }

    private async Task<ExplorerViewModel> LoadAsync(FolderClickMode mode = FolderClickMode.SingleClick)
    {
        var viewModel = new ExplorerViewModel(trash: _trash) { FolderClickMode = mode };
        await viewModel.SetModeAsync(ExplorerMode.FileSystem);
        await viewModel.LoadAsync(new SolutionTarget(_root, SolutionPath: null, ProjectPaths: []));
        return viewModel;
    }

    /// <summary>A recarga da árvore reescreve <c>Nodes</c> em outra thread: leitura no meio da troca conta como "ainda não".</summary>
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!Holds(condition))
            await Task.Delay(10, timeout.Token);
    }

    private static bool Holds(Func<bool> condition)
    {
        try
        {
            return condition();
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static FileTreeNode Node(ExplorerViewModel viewModel, string name) => viewModel.Nodes.Single(node => node.Name == name);

    [Theory(DisplayName = "Deve abrir o arquivo em prévia com um clique e fixar com dois, conforme a configuração")]
    [Trait("Category", "Success")]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Click_File_ShouldOpenPreviewOnlyInSingleClickMode(bool doubleClickMode, bool opensOnClick)
    {
        // Arrange
        var path = Touch("Program.cs");
        var viewModel = await LoadAsync(doubleClickMode ? FolderClickMode.DoubleClick : FolderClickMode.SingleClick);
        var opened = new List<(string Path, bool Preview)>();
        viewModel.FileActivated += (file, preview) => opened.Add((file, preview));

        // Act
        await viewModel.OnClickedAsync(Node(viewModel, "Program.cs"));
        var afterClick = opened.ToList();
        await viewModel.OnDoubleClickedAsync(Node(viewModel, "Program.cs"));

        // Assert
        afterClick.ShouldBe(opensOnClick ? [(path, true)] : []);
        opened[^1].ShouldBe((path, false));
    }

    [Fact(DisplayName = "Deve criar o arquivo na pasta selecionada, abrir e selecionar o arquivo novo")]
    [Trait("Category", "Success")]
    public async Task ConfirmEditAsync_NewFileInFolder_ShouldCreateAndOpen()
    {
        // Arrange
        Touch("src", "Program.cs");
        var viewModel = await LoadAsync();
        viewModel.SelectedNode = Node(viewModel, "src");
        string? opened = null;
        viewModel.FileActivated += (file, _) => opened = file;
        await viewModel.BeginCreateAsync(isDirectory: false);
        var draft = viewModel.Editing!;
        var draftIndex = viewModel.Nodes.IndexOf(draft);
        draft.EditText = "Order.cs";

        // Act
        var created = await viewModel.ConfirmEditAsync();

        // Assert
        var expected = Path.Combine(_root, "src", "Order.cs");
        draftIndex.ShouldBe(1);
        draft.Depth.ShouldBe(1);
        created.ShouldBeTrue();
        File.Exists(expected).ShouldBeTrue();
        opened.ShouldBe(expected);
        viewModel.Editing.ShouldBeNull();
        viewModel.Nodes.ShouldNotContain(node => node.IsDraft);
        viewModel.SelectedNode!.FullPath.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve criar a pasta ao lado do arquivo selecionado, sem abrir nada")]
    [Trait("Category", "Success")]
    public async Task ConfirmEditAsync_NewFolderFromFile_ShouldCreateInParent()
    {
        // Arrange
        Touch("src", "Program.cs");
        var viewModel = await LoadAsync();
        await viewModel.ToggleAsync(Node(viewModel, "src"));
        viewModel.SelectedNode = Node(viewModel, "Program.cs");
        var opened = false;
        viewModel.FileActivated += (_, _) => opened = true;
        await viewModel.BeginCreateAsync(isDirectory: true);
        viewModel.Editing!.EditText = "Models";

        // Act
        await viewModel.ConfirmEditAsync();

        // Assert
        Directory.Exists(Path.Combine(_root, "src", "Models")).ShouldBeTrue();
        opened.ShouldBeFalse();
        viewModel.SelectedNode!.Name.ShouldBe("Models");
    }

    [Theory(DisplayName = "Deve manter o campo aberto com o motivo quando o nome não servir")]
    [Trait("Category", "Failed")]
    [InlineData("", "explorer_name_empty")]
    [InlineData("a/b.cs", "explorer_name_invalid")]
    [InlineData("..", "explorer_name_invalid")]
    [InlineData("Program.cs", "explorer_name_taken")]
    public async Task ConfirmEditAsync_BadName_ShouldKeepEditingWithError(string name, string code)
    {
        // Arrange
        Touch("Program.cs");
        var viewModel = await LoadAsync();
        await viewModel.BeginCreateAsync(isDirectory: false);
        var draft = viewModel.Editing!;
        draft.EditText = name;

        // Act
        var created = await viewModel.ConfirmEditAsync();

        // Assert
        created.ShouldBeFalse();
        viewModel.Editing.ShouldBe(draft);
        draft.EditError.ShouldBe(ExplorerFiles.Validate(_root, name).Error!.Message);
        ExplorerFiles.Validate(_root, name).Error!.Code.ShouldBe(code);
        Directory.GetFileSystemEntries(_root).ShouldBe([Path.Combine(_root, "Program.cs")]);
    }

    [Fact(DisplayName = "Deve tirar a linha provisória e voltar a seleção ao cancelar um item novo")]
    [Trait("Category", "Success")]
    public async Task CancelEdit_Draft_ShouldRemoveLineAndRestoreSelection()
    {
        // Arrange
        Touch("Program.cs");
        var viewModel = await LoadAsync();
        var selected = Node(viewModel, "Program.cs");
        viewModel.SelectedNode = selected;
        await viewModel.BeginCreateAsync(isDirectory: false);
        viewModel.Editing!.EditText = "Novo.cs";

        // Act
        viewModel.CancelEdit();

        // Assert
        viewModel.Nodes.ShouldNotContain(node => node.IsDraft);
        viewModel.SelectedNode.ShouldBe(selected);
        File.Exists(Path.Combine(_root, "Novo.cs")).ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve esperar o fim da edição para recarregar a árvore, sem sumir com o campo")]
    [Trait("Category", "Success")]
    public async Task RefreshAsync_WhileEditing_ShouldWaitForEditToFinish()
    {
        // Arrange
        Touch("Program.cs");
        var viewModel = await LoadAsync();
        await viewModel.BeginCreateAsync(isDirectory: false);
        var draft = viewModel.Editing!;
        Touch("Outro.cs");

        // Act
        await viewModel.RefreshAsync();
        var duringEdit = viewModel.Nodes.Select(node => node.Name).ToList();
        viewModel.CancelEdit();
        await WaitUntilAsync(() => viewModel.Nodes.Any(node => node.Name == "Outro.cs"));

        // Assert
        viewModel.Nodes.ShouldNotContain(node => node.IsDraft);
        duringEdit.ShouldBe([string.Empty, "Program.cs"]);
        draft.IsEditing.ShouldBeFalse();
        viewModel.Nodes.Select(node => node.Name).ShouldBe(["Outro.cs", "Program.cs"]);
    }

    [Theory(DisplayName = "Deve renomear no disco e avisar o caminho novo, inclusive trocando só maiúsculas")]
    [Trait("Category", "Success")]
    [InlineData("Pedido.cs")]
    [InlineData("ORDER.cs")]
    public async Task ConfirmEditAsync_Rename_ShouldMoveAndNotify(string newName)
    {
        // Arrange
        var path = Touch("Order.cs");
        var viewModel = await LoadAsync();
        ExplorerItemMoved? moved = null;
        viewModel.ItemMoved += change => moved = change;
        viewModel.BeginRename(Node(viewModel, "Order.cs"));
        viewModel.Editing!.EditText = newName;

        // Act
        var renamed = await viewModel.ConfirmEditAsync();

        // Assert
        var expected = Path.Combine(_root, newName);
        renamed.ShouldBeTrue();
        Directory.GetFiles(_root).ShouldBe([expected]);
        moved.ShouldBe(new ExplorerItemMoved(path, expected, IsDirectory: false));
        viewModel.SelectedNode!.Name.ShouldBe(newName);
    }

    [Fact(DisplayName = "Não deve mexer no disco quando o nome continuar igual")]
    [Trait("Category", "Success")]
    public async Task ConfirmEditAsync_SameName_ShouldJustClose()
    {
        // Arrange
        Touch("Order.cs");
        var viewModel = await LoadAsync();
        var moved = false;
        viewModel.ItemMoved += _ => moved = true;
        viewModel.BeginRename(Node(viewModel, "Order.cs"));

        // Act
        var renamed = await viewModel.ConfirmEditAsync();

        // Assert
        renamed.ShouldBeTrue();
        moved.ShouldBeFalse();
        viewModel.Editing.ShouldBeNull();
    }

    [Theory(DisplayName = "Deve permitir renomear e mandar para a Lixeira só arquivos e pastas de verdade")]
    [Trait("Category", "Success")]
    [InlineData("File", true)]
    [InlineData("Folder", true)]
    [InlineData("Project", false)]
    [InlineData("Solution", false)]
    [InlineData("SolutionFolder", false)]
    public void CanRename_NodeKind_ShouldAllowOnlyFileSystemItems(string kind, bool expected)
    {
        // Arrange
        var node = new FileTreeNode(Path.Combine(_root, "item"), Enum.Parse<FileTreeNodeKind>(kind), depth: 0);

        // Act
        var allowed = ExplorerViewModel.CanRename(node);

        // Assert
        allowed.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve mandar a pasta para a Lixeira, avisar e selecionar o item seguinte")]
    [Trait("Category", "Success")]
    public async Task TrashAsync_Folder_ShouldTrashAndSelectNext()
    {
        // Arrange
        Touch("src", "Program.cs");
        Touch("README.md");
        var viewModel = await LoadAsync();
        ExplorerItemTrashed? trashed = null;
        viewModel.ItemTrashed += change => trashed = change;

        // Act
        var result = await viewModel.TrashAsync(Node(viewModel, "src"));

        // Assert
        var folder = Path.Combine(_root, "src");
        result.IsSuccess.ShouldBeTrue();
        _trash.Trashed.ShouldBe([folder]);
        trashed.ShouldBe(new ExplorerItemTrashed(folder, IsDirectory: true));
        viewModel.SelectedNode!.Name.ShouldBe("README.md");
    }

    [Fact(DisplayName = "Deve mostrar o aviso e manter o item quando a Lixeira falhar")]
    [Trait("Category", "Failed")]
    public async Task TrashAsync_TrashFails_ShouldShowNoticeAndKeepItem()
    {
        // Arrange
        var path = Touch("Program.cs");
        _trash.Failure = Error.Unavailable("Lixeira indisponível neste sistema.", "trash_unavailable");
        var viewModel = await LoadAsync();
        var notified = false;
        viewModel.ItemTrashed += _ => notified = true;

        // Act
        var result = await viewModel.TrashAsync(Node(viewModel, "Program.cs"));

        // Assert
        result.Error!.Code.ShouldBe("trash_unavailable");
        viewModel.Notice.ShouldBe("Lixeira indisponível neste sistema.");
        notified.ShouldBeFalse();
        File.Exists(path).ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve copiar o caminho relativo à raiz e não ter caminho para pasta de solução")]
    [Trait("Category", "Success")]
    public async Task PathOf_Nodes_ShouldBeRelativeToRoot()
    {
        // Arrange
        Touch("src", "Program.cs");
        var viewModel = await LoadAsync();
        await viewModel.ToggleAsync(Node(viewModel, "src"));
        var file = Node(viewModel, "Program.cs");
        var solutionFolder = new FileTreeNode("virtual", FileTreeNodeKind.SolutionFolder, depth: 0);

        // Act
        var (absolute, relative, none) = (viewModel.PathOf(file, relative: false), viewModel.PathOf(file, relative: true), viewModel.PathOf(solutionFolder, relative: false));

        // Assert
        absolute.ShouldBe(Path.Combine(_root, "src", "Program.cs"));
        relative.ShouldBe(Path.Combine("src", "Program.cs"));
        none.ShouldBeNull();
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}