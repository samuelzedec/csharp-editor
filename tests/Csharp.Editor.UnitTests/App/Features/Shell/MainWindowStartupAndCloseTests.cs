using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.App.Features.Explorer;
using Csharp.Editor.App.Features.Problems;
using Csharp.Editor.App.Features.Settings;
using Csharp.Editor.App.Features.Shell;
using Csharp.Editor.App.Features.StatusBar;
using Csharp.Editor.App.Features.Terminal;
using Csharp.Editor.App.Features.Welcome;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Metrics;
using Csharp.Editor.App.Infrastructure.Persistence;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.Protocol.Lsp.Diagnostics;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Roslyn;

using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

namespace Csharp.Editor.UnitTests.App.Features.Shell;

/// <summary>Regressão do comportamento ao iniciar e do fechar solução (Fase 1A, E2).</summary>
public sealed class MainWindowStartupAndCloseTests : IAsyncDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"shell-{Guid.NewGuid():N}");
    private readonly string _solution;
    private readonly ILanguageServerHost _host = Substitute.For<ILanguageServerHost>();
    private readonly FakeDialogs _dialogs = new();
    private readonly DocumentSyncFeature _sync = new();
    private readonly DiagnosticsFeature _diagnostics;
    private readonly MetricsLog _metrics;
    private readonly SettingsService _settings;
    private readonly InMemoryRecentStore _recents = new();

    public MainWindowStartupAndCloseTests()
    {
        Directory.CreateDirectory(_root);
        _solution = Path.Combine(_root, "Amostra.slnx");
        File.WriteAllText(_solution, "<Solution />");
        var paths = new AppPaths { UserDataDirectory = Path.Combine(_root, "data"), LogsDirectory = Path.Combine(_root, "logs") };
        _settings = new SettingsService(new JsonFileStore(NullLogger<JsonFileStore>.Instance), paths);
        _diagnostics = new DiagnosticsFeature(_sync);
        _metrics = new MetricsLog(paths);
        _host.OpenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Result.Success());
        _host.Target.Returns(new SolutionTarget(_root, _solution, []));
    }

    [Fact(DisplayName = "Deve iniciar na tela inicial sem argumento, mesmo com recentes")]
    [Trait("Category", "Success")]
    public async Task InitializeAsync_WithoutArgument_ShouldStayOnWelcomeScreen()
    {
        // Arrange
        _recents.Saved = RecentSolutionList.Empty.Touch(_solution, "Amostra", DateTimeOffset.UtcNow);
        var viewModel = CreateViewModel();

        // Act
        await viewModel.InitializeAsync();

        // Assert
        viewModel.IsSolutionOpen.ShouldBeFalse();
        await _host.DidNotReceive().OpenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Deve abrir a solução passada na linha de comando")]
    [Trait("Category", "Success")]
    public async Task InitializeAsync_WithArgument_ShouldOpenSolution()
    {
        // Arrange
        var viewModel = CreateViewModel();
        viewModel.InitialPath = _solution;

        // Act
        await viewModel.InitializeAsync();

        // Assert
        viewModel.IsSolutionOpen.ShouldBeTrue();
        await _host.Received(1).OpenAsync(_solution, Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Deve reabrir a última solução quando a configuração Ao iniciar pedir")]
    [Trait("Category", "Success")]
    public async Task InitializeAsync_ReopenLast_ShouldOpenMostRecent()
    {
        // Arrange
        _recents.Saved = RecentSolutionList.Empty.Touch(_solution, "Amostra", DateTimeOffset.UtcNow);
        await _settings.UpdateAsync(current => current with { OnStartup = StartupBehavior.ReopenLastSolution }, TestContext.Current.CancellationToken);
        var viewModel = CreateViewModel();

        // Act
        await viewModel.InitializeAsync();

        // Assert
        viewModel.IsSolutionOpen.ShouldBeTrue();
        await _host.Received(1).OpenAsync(_solution, Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Deve fechar abas e servidor e voltar à tela inicial com a solução no topo dos recentes")]
    [Trait("Category", "Success")]
    public async Task CloseSolutionAsync_Confirmed_ShouldReturnToWelcomeWithSolutionOnTop()
    {
        // Arrange
        var viewModel = CreateViewModel();
        viewModel.InitialPath = _solution;
        await viewModel.InitializeAsync();
        await viewModel.Welcome.RecordOpenedAsync("/outra/Outra.slnx", "Outra", TestContext.Current.CancellationToken);
        await viewModel.Editor.OpenAsync(CreateFile("Program.cs"));

        // Act
        await viewModel.CloseSolutionAsync();

        // Assert
        viewModel.IsSolutionOpen.ShouldBeFalse();
        viewModel.SolutionName.ShouldBeNull();
        viewModel.Editor.Tabs.ShouldBeEmpty();
        viewModel.StatusBar.Status.ShouldBe(ServerStatus.Stopped);
        await _host.Received(1).CloseAsync(Arg.Any<CancellationToken>());
        _recents.Saved.Items[0].Path.ShouldBe(Path.GetFullPath(_solution));
    }

    [Fact(DisplayName = "Deve manter a solução aberta quando o usuário cancelar a confirmação de arquivos não salvos")]
    [Trait("Category", "Failed")]
    public async Task CloseSolutionAsync_Cancelled_ShouldKeepEverythingOpen()
    {
        // Arrange
        _dialogs.SaveChoice = SaveChoice.Cancel;
        var viewModel = CreateViewModel();
        viewModel.InitialPath = _solution;
        await viewModel.InitializeAsync();
        var document = await viewModel.Editor.OpenAsync(CreateFile("Program.cs"));
        document!.Document.Insert(0, "// alterado\n");

        // Act
        await viewModel.CloseSolutionAsync();

        // Assert
        viewModel.IsSolutionOpen.ShouldBeTrue();
        viewModel.Editor.Tabs.Count.ShouldBe(1);
        await _host.DidNotReceive().CloseAsync(Arg.Any<CancellationToken>());
    }

    public async ValueTask DisposeAsync()
    {
        await _metrics.DisposeAsync();
        await _diagnostics.DisposeAsync();
        await _sync.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }

    private string CreateFile(string name)
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, "class Program { }\n");
        return path;
    }

    private MainWindowViewModel CreateViewModel()
    {
        var editor = new EditorWorkspaceViewModel(_sync, _dialogs, settings: _settings);
        return new MainWindowViewModel(
            _host,
            new InlineDispatcher(),
            _dialogs,
            new CommandRegistry(),
            new KeymapProvider(NullLogger<KeymapProvider>.Instance),
            new ExternalTerminal(),
            _settings,
            _diagnostics,
            _metrics,
            new SettingsViewModel(_settings, editor),
            new WelcomeViewModel(_recents),
            editor,
            new ExplorerViewModel(new InlineDispatcher()),
            new ProblemsViewModel(),
            new StatusBarViewModel(),
            NullLogger<MainWindowViewModel>.Instance);
    }

    private sealed class InMemoryRecentStore : IRecentSolutionsStore
    {
        public RecentSolutionList Saved { get; set; } = RecentSolutionList.Empty;

        public Task<RecentSolutionList> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Saved);

        public Task SaveAsync(RecentSolutionList list, CancellationToken cancellationToken)
        {
            Saved = list;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeDialogs : IDialogService
    {
        public SaveChoice SaveChoice { get; set; } = SaveChoice.Discard;

        public Task<string?> PickSolutionAsync() => Task.FromResult<string?>(null);

        public Task<string?> PickFolderAsync() => Task.FromResult<string?>(null);

        public Task<SaveChoice> AskSaveChangesAsync(string message) => Task.FromResult(SaveChoice);

        public void ShowSettings(SettingsViewModel settings)
        {
        }
    }

    private sealed class InlineDispatcher : IUiDispatcher
    {
        public void Post(Action action) => action();
    }
}