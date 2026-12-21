using Csharp.Editor.App.Features.Explorer;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Protocol.Roslyn;

namespace Csharp.Editor.UnitTests.App.Features.Explorer;

public sealed class ExplorerSolutionModeTests : IDisposable
{
    private const string Solution = """
        <Solution>
          <Folder Name="/src/">
            <Project Path="src/App/App.csproj" />
          </Folder>
          <Folder Name="/tests/">
            <Project Path="tests/App.Tests/App.Tests.csproj" />
          </Folder>
          <Folder Name="/Solution Items/">
            <File Path="README.md" />
          </Folder>
          <Project Path="tools/Tool/Tool.csproj" />
        </Solution>
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"explorer-sln-{Guid.NewGuid():N}");

    public ExplorerSolutionModeTests()
    {
        Directory.CreateDirectory(_root);
        Write("Demo.slnx", Solution);
        Write("README.md");
        Write("src/App/App.csproj");
        Write("src/App/MainWindow.axaml");
        Write("src/App/MainWindow.axaml.cs");
        Write("src/App/appsettings.json");
        Write("src/App/appsettings.Development.json");
        Write("src/App/Views/Home.cs");
        Write("src/App/bin/Debug/App.dll");
        Write("src/App/obj/project.assets.json");
        Write("tests/App.Tests/App.Tests.csproj");
        Write("tools/Tool/Tool.csproj");
    }

    private string SolutionPath => Path.Combine(_root, "Demo.slnx");

    private SolutionTarget Target => new(_root, SolutionPath, ProjectPaths: []);

    private string Full(string relative) => Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));

    private void Write(string relative, string content = "")
    {
        var path = Full(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    [Fact(DisplayName = "Deve mostrar a solução com pastas de solução e projetos lidos do .slnx")]
    [Trait("Category", "Success")]
    public async Task LoadAsync_SolutionMode_ShouldShowSolutionStructure()
    {
        // Arrange
        var viewModel = new ExplorerViewModel();

        // Act
        await viewModel.LoadAsync(Target);

        // Assert
        viewModel.Mode.ShouldBe(ExplorerMode.Solution);
        viewModel.Nodes.Select(node => (node.Name, node.Kind, node.Depth)).ShouldBe(
        [
            ("Demo", FileTreeNodeKind.Solution, 0),
            ("Solution Items", FileTreeNodeKind.SolutionFolder, 1),
            ("src", FileTreeNodeKind.SolutionFolder, 1),
            ("tests", FileTreeNodeKind.SolutionFolder, 1),
            ("Tool", FileTreeNodeKind.Project, 1),
        ]);
        viewModel.Nodes[0].IsExpanded.ShouldBeTrue();
        viewModel.Nodes[0].Icon.ShouldBe(FileIcons.Solution);
        viewModel.Nodes.Single(node => node.Name == "Tool").Icon.ShouldBe(FileIcons.Project);
        viewModel.Notice.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve mostrar o conteúdo do projeto sem bin e obj e com arquivos aninhados")]
    [Trait("Category", "Success")]
    public async Task ToggleAsync_Project_ShouldShowFilteredAndNestedContent()
    {
        // Arrange
        var viewModel = new ExplorerViewModel();
        await viewModel.LoadAsync(Target);
        await viewModel.ToggleAsync(viewModel.Nodes.Single(node => node.Name == "src"));
        var project = viewModel.Nodes.Single(node => node.Name == "App");

        // Act
        await viewModel.ToggleAsync(project);

        // Assert
        var index = viewModel.Nodes.IndexOf(project);
        var children = viewModel.Nodes.Skip(index + 1).TakeWhile(node => node.Depth > project.Depth).ToList();
        children.Select(node => node.Name).ShouldBe(["Views", "App.csproj", "appsettings.json", "MainWindow.axaml"]);
        children.Single(node => node.Name == "appsettings.json").PresetChildren!.Select(node => node.Name).ShouldBe(["appsettings.Development.json"]);
        children.Single(node => node.Name == "MainWindow.axaml").PresetChildren!.Select(node => node.Name).ShouldBe(["MainWindow.axaml.cs"]);
    }

    [Fact(DisplayName = "Deve alternar para o sistema de arquivos e mostrar também os arquivos da raiz")]
    [Trait("Category", "Success")]
    public async Task ToggleViewAsync_FromSolution_ShouldShowFileSystem()
    {
        // Arrange
        var viewModel = new ExplorerViewModel();
        await viewModel.LoadAsync(Target);

        // Act
        await viewModel.ToggleViewAsync();

        // Assert
        viewModel.Mode.ShouldBe(ExplorerMode.FileSystem);
        viewModel.Nodes.Select(node => node.Name).ShouldBe(["src", "tests", "tools", "Demo.slnx", "README.md"]);
    }

    [Fact(DisplayName = "Deve restaurar o modo salvo e gravar o novo modo ao alternar")]
    [Trait("Category", "Success")]
    public async Task LoadAsync_WithSavedMode_ShouldRestoreAndPersist()
    {
        // Arrange
        var store = new InMemoryExplorerStateStore(new ExplorerState(ExplorerMode.FileSystem));
        var viewModel = new ExplorerViewModel(stateStore: store);

        // Act
        await viewModel.LoadAsync(Target);
        var restored = viewModel.Mode;
        await viewModel.ToggleViewAsync();

        // Assert
        restored.ShouldBe(ExplorerMode.FileSystem);
        store.State.Mode.ShouldBe(ExplorerMode.Solution);
    }

    [Fact(DisplayName = "Deve manter pastas abertas e mostrar arquivos novos ao recarregar")]
    [Trait("Category", "Success")]
    public async Task RefreshAsync_AfterNewFile_ShouldPreserveExpansion()
    {
        // Arrange
        var viewModel = new ExplorerViewModel();
        await viewModel.SetModeAsync(ExplorerMode.FileSystem);
        await viewModel.LoadAsync(Target);
        await viewModel.ToggleAsync(viewModel.Nodes.Single(node => node.Name == "tools"));
        Write("tools/notes.txt");

        // Act
        await viewModel.RefreshAsync();

        // Assert
        viewModel.Nodes.Single(node => node.Name == "tools").IsExpanded.ShouldBeTrue();
        viewModel.Nodes.ShouldContain(node => node.Name == "notes.txt" && node.Depth == 1);
    }

    [Fact(DisplayName = "Deve expandir os ancestrais e selecionar o arquivo revelado")]
    [Trait("Category", "Success")]
    public async Task RevealAsync_FileInsideProject_ShouldExpandAndSelect()
    {
        // Arrange
        var viewModel = new ExplorerViewModel();
        await viewModel.LoadAsync(Target);

        // Act
        var revealed = await viewModel.RevealAsync(Full("src/App/Views/Home.cs"));

        // Assert
        revealed.ShouldBeTrue();
        viewModel.SelectedNode!.FullPath.ShouldBe(Full("src/App/Views/Home.cs"));
        viewModel.Nodes.Where(node => node.Name is "src" or "App" or "Views").ShouldAllBe(node => node.IsExpanded);
    }

    [Fact(DisplayName = "Deve revelar arquivo aninhado expandindo o arquivo pai")]
    [Trait("Category", "Success")]
    public async Task RevealAsync_NestedFile_ShouldExpandParentFile()
    {
        // Arrange
        var viewModel = new ExplorerViewModel();
        await viewModel.LoadAsync(Target);

        // Act
        var revealed = await viewModel.RevealAsync(Full("src/App/MainWindow.axaml.cs"));

        // Assert
        revealed.ShouldBeTrue();
        viewModel.Nodes.Single(node => node.Name == "MainWindow.axaml").IsExpanded.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve devolver falso ao revelar arquivo fora da solução")]
    [Trait("Category", "Failed")]
    public async Task RevealAsync_FileOutsideTree_ShouldReturnFalse()
    {
        // Arrange
        var viewModel = new ExplorerViewModel();
        await viewModel.LoadAsync(Target);

        // Act
        var revealed = await viewModel.RevealAsync(Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.cs"));

        // Assert
        revealed.ShouldBeFalse();
        viewModel.SelectedNode.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve avisar e listar os projetos encontrados quando a solução estiver inválida")]
    [Trait("Category", "Failed")]
    public async Task LoadAsync_InvalidSolution_ShouldShowNoticeAndFallback()
    {
        // Arrange
        Write("Demo.slnx", "<Solution><Project Path=");
        var target = new SolutionTarget(_root, SolutionPath, [Full("tools/Tool/Tool.csproj")]);
        var viewModel = new ExplorerViewModel();

        // Act
        await viewModel.LoadAsync(target);

        // Assert
        viewModel.Notice.ShouldNotBeNull();
        viewModel.Nodes.Select(node => node.Name).ShouldBe(["Demo", "Tool"]);
    }

    [Fact(DisplayName = "Deve recarregar sozinho quando um arquivo for criado no disco")]
    [Trait("Category", "Success")]
    public async Task Watcher_FileCreated_ShouldRefreshTree()
    {
        // Arrange
        var viewModel = new ExplorerViewModel(new InlineDispatcher()) { WatcherDebounce = TimeSpan.FromMilliseconds(50) };
        await viewModel.SetModeAsync(ExplorerMode.FileSystem);
        await viewModel.LoadAsync(Target);
        await Task.Delay(200, TestContext.Current.CancellationToken);

        // Act
        Write("CHANGELOG.md");

        // Assert
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!viewModel.Nodes.Any(node => node.Name == "CHANGELOG.md") && DateTime.UtcNow < deadline)
            await Task.Delay(50, TestContext.Current.CancellationToken);
        viewModel.Nodes.ShouldContain(node => node.Name == "CHANGELOG.md");
        viewModel.Dispose();
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class InMemoryExplorerStateStore(ExplorerState state) : IExplorerStateStore
    {
        public ExplorerState State { get; private set; } = state;

        public Task<ExplorerState> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(State);

        public Task SaveAsync(ExplorerState state, CancellationToken cancellationToken)
        {
            State = state;
            return Task.CompletedTask;
        }
    }

    private sealed class InlineDispatcher : IUiDispatcher
    {
        private readonly Lock _gate = new();

        public void Post(Action action)
        {
            lock (_gate)
                action();
        }
    }
}