using Csharp.Editor.App.Features.Explorer;
using Csharp.Editor.Protocol.Roslyn;

namespace Csharp.Editor.UnitTests.App.Features.Explorer;

public sealed class ExplorerViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"explorer-{Guid.NewGuid():N}");

    public ExplorerViewModelTests() => Directory.CreateDirectory(_root);

    private void Touch(params string[] relative)
    {
        var path = Path.Combine([_root, .. relative]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Empty);
    }

    private static async Task LoadFileSystemAsync(ExplorerViewModel viewModel, string root)
    {
        await viewModel.SetModeAsync(ExplorerMode.FileSystem);
        await viewModel.LoadAsync(new SolutionTarget(root, SolutionPath: null, ProjectPaths: []));
    }

    [Fact(DisplayName = "Deve listar pastas antes de arquivos e ignorar bin, obj, .git, .vs e .idea")]
    [Trait("Category", "Success")]
    public async Task LoadAsync_MixedEntries_ShouldOrderAndSkipIgnored()
    {
        // Arrange
        Touch("b.cs");
        Touch("A.cs");
        Touch("src", "x.cs");
        Touch("bin", "y.dll");
        Touch("obj", "z.json");
        Touch(".git", "HEAD");
        Touch(".vs", "a");
        Touch(".idea", "b");
        var viewModel = new ExplorerViewModel();

        // Act
        await LoadFileSystemAsync(viewModel, _root);

        // Assert
        viewModel.Nodes.Select(node => node.Name).ShouldBe(["src", "A.cs", "b.cs"]);
        viewModel.Nodes.ShouldAllBe(node => node.Depth == 0);
    }

    [Fact(DisplayName = "Deve inserir os filhos logo abaixo da pasta quando ela for expandida")]
    [Trait("Category", "Success")]
    public async Task ToggleAsync_CollapsedFolder_ShouldInsertChildrenBelow()
    {
        // Arrange
        Touch("src", "Inner", "deep.cs");
        Touch("src", "Program.cs");
        Touch("z.cs");
        var viewModel = new ExplorerViewModel();
        await LoadFileSystemAsync(viewModel, _root);

        // Act
        await viewModel.ToggleAsync(viewModel.Nodes[0]);

        // Assert
        viewModel.Nodes.Select(node => (node.Name, node.Depth)).ShouldBe([("src", 0), ("Inner", 1), ("Program.cs", 1), ("z.cs", 0)]);
        viewModel.Nodes[0].IsExpanded.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve remover todos os descendentes quando a pasta for recolhida")]
    [Trait("Category", "Success")]
    public async Task ToggleAsync_ExpandedFolder_ShouldRemoveDescendants()
    {
        // Arrange
        Touch("src", "Inner", "deep.cs");
        Touch("z.cs");
        var viewModel = new ExplorerViewModel();
        await LoadFileSystemAsync(viewModel, _root);
        await viewModel.ToggleAsync(viewModel.Nodes[0]);
        await viewModel.ToggleAsync(viewModel.Nodes[1]);

        // Act
        await viewModel.ToggleAsync(viewModel.Nodes[0]);

        // Assert
        viewModel.Nodes.Select(node => node.Name).ShouldBe(["src", "z.cs"]);
        viewModel.Nodes[0].IsExpanded.ShouldBeFalse();
    }

    [Theory(DisplayName = "Deve abrir a pasta com um clique no modo padrão e com dois no modo duplo clique")]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [Trait("Category", "Success")]
    public async Task Click_Folder_ShouldRespectFolderClickMode(bool doubleClickMode, bool expandedAfterClick, bool expandedAfterDoubleClick)
    {
        // Arrange
        Touch("src", "Program.cs");
        var viewModel = new ExplorerViewModel { FolderClickMode = doubleClickMode ? FolderClickMode.DoubleClick : FolderClickMode.SingleClick };
        await LoadFileSystemAsync(viewModel, _root);
        var folder = viewModel.Nodes[0];

        // Act
        await viewModel.OnClickedAsync(folder);
        var afterClick = folder.IsExpanded;
        if (folder.IsExpanded)
            await viewModel.ToggleAsync(folder);
        await viewModel.OnDoubleClickedAsync(folder);

        // Assert
        afterClick.ShouldBe(expandedAfterClick);
        folder.IsExpanded.ShouldBe(expandedAfterDoubleClick);
    }

    [Fact(DisplayName = "Deve usar clique simples nas pastas por padrão")]
    [Trait("Category", "Success")]
    public void FolderClickMode_Default_ShouldBeSingleClick()
    {
        // Act
        var viewModel = new ExplorerViewModel();

        // Assert
        viewModel.FolderClickMode.ShouldBe(FolderClickMode.SingleClick);
    }

    [Fact(DisplayName = "Deve avisar a ativação quando um arquivo for ativado")]
    [Trait("Category", "Success")]
    public async Task ActivateAsync_File_ShouldRaiseFileActivated()
    {
        // Arrange
        Touch("Program.cs");
        var viewModel = new ExplorerViewModel();
        await LoadFileSystemAsync(viewModel, _root);
        string? activated = null;
        viewModel.FileActivated += (path, _) => activated = path;

        // Act
        await viewModel.ActivateAsync(viewModel.Nodes[0]);

        // Assert
        activated.ShouldBe(Path.Combine(_root, "Program.cs"));
    }

    [Fact(DisplayName = "Deve ficar vazio quando a pasta raiz não existir")]
    [Trait("Category", "Failed")]
    public async Task LoadAsync_MissingDirectory_ShouldBeEmpty()
    {
        // Arrange
        var viewModel = new ExplorerViewModel();

        // Act
        await LoadFileSystemAsync(viewModel, Path.Combine(_root, "nao-existe"));

        // Assert
        viewModel.Nodes.ShouldBeEmpty();
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}