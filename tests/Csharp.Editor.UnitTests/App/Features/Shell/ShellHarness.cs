using Csharp.Editor.App.Features.Claude;
using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.App.Features.Explorer;
using Csharp.Editor.App.Features.Layout;
using Csharp.Editor.App.Features.Problems;
using Csharp.Editor.App.Features.Settings;
using Csharp.Editor.App.Features.Shell;
using Csharp.Editor.App.Features.StatusBar;
using Csharp.Editor.App.Features.Terminal;
using Csharp.Editor.App.Features.Welcome;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Metrics;
using Csharp.Editor.App.Infrastructure.Persistence;
using Csharp.Editor.Core.Agent;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.Protocol.Lsp.Diagnostics;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Roslyn;
using Csharp.Editor.UnitTests.App.Features.Terminal;

using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

namespace Csharp.Editor.UnitTests.App.Features.Shell;

/// <summary>Monta o <see cref="MainWindowViewModel"/> com servidor e diálogos falsos, numa pasta temporária.</summary>
internal sealed class ShellHarness : IAsyncDisposable
{
    private readonly DocumentSyncFeature _sync = new();
    private readonly DiagnosticsFeature _diagnostics;
    private readonly MetricsLog _metrics;

    public ShellHarness()
    {
        Directory.CreateDirectory(Root);
        Solution = Path.Combine(Root, "Amostra.slnx");
        File.WriteAllText(Solution, "<Solution />");
        var paths = new AppPaths { UserDataDirectory = Path.Combine(Root, "data"), LogsDirectory = Path.Combine(Root, "logs") };
        Settings = new SettingsService(new JsonFileStore(NullLogger<JsonFileStore>.Instance), paths);
        _diagnostics = new DiagnosticsFeature(_sync);
        _metrics = new MetricsLog(paths);
        Keymaps = new KeymapProvider(NullLogger<KeymapProvider>.Instance, Path.Combine(paths.UserDataDirectory, KeymapProvider.UserFileName), Commands, TimeSpan.FromMilliseconds(50));
        Host.OpenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Result.Success());
        Host.Target.Returns(new SolutionTarget(Root, Solution, []));
    }

    public string Root { get; } = Path.Combine(Path.GetTempPath(), $"shell-{Guid.NewGuid():N}");

    public string Solution { get; }

    public ILanguageServerHost Host { get; } = Substitute.For<ILanguageServerHost>();

    public FakeDialogs Dialogs { get; } = new();

    public SettingsService Settings { get; }

    public InMemoryRecentStore Recents { get; } = new();

    public CommandRegistry Commands { get; } = new();

    public InMemoryLayoutStore Layouts { get; } = new();

    public IAgentSession Agent { get; } = Substitute.For<IAgentSession>();

    public Tests.FakeTestSession TestSession { get; } = new();

    public InMemoryClaudeStore ClaudeStates { get; } = new();

    public KeymapProvider Keymaps { get; }

    public FakeTerminalLauncher Terminals { get; } = new();

    public FakeClipboard Clipboard { get; } = new();

    public Explorer.FakeFileTrash Trash { get; } = new();

    public FakeUrlLauncher Urls { get; } = new();

    /// <summary>Processos abertos pelo painel Executar (separados dos shells do Terminal).</summary>
    public FakeTerminalLauncher RunProcesses { get; } = new();

    /// <summary>Resposta do <c>dotnet build</c> da barra de execução.</summary>
    public Func<IReadOnlyList<string>, Csharp.Editor.Protocol.Dotnet.DotnetCommandResult> Dotnet { get; set; } = _ => new(0, []);

    /// <summary>Projetos executáveis que a barra de execução acha na solução.</summary>
    public List<Csharp.Editor.Core.Running.RunnableProject> Runnables { get; } = [];

    public Testing.FakeDotnetCli DotnetCli => _dotnetCli ??= new Testing.FakeDotnetCli(arguments => Dotnet(arguments));

    private Testing.FakeDotnetCli? _dotnetCli;

    public string CreateFile(string name, string text = "class Program { }\n")
    {
        var path = Path.Combine(Root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    public MainWindowViewModel CreateViewModel()
    {
        var editor = new EditorWorkspaceViewModel(_sync, Dialogs, settings: Settings);
        return new MainWindowViewModel(
            Host,
            new InlineDispatcher(),
            Dialogs,
            Commands,
            Keymaps,
            new ExternalTerminal(),
            Settings,
            _diagnostics,
            _metrics,
            new SettingsViewModel(Settings, editor, Keymaps, Commands, new InlineDispatcher()),
            new WelcomeViewModel(Recents),
            editor,
            new ExplorerViewModel(new InlineDispatcher(), trash: Trash),
            new ProblemsViewModel(),
            new StatusBarViewModel(),
            NullLogger<MainWindowViewModel>.Instance,
            new ToolWindowsViewModel(Layouts, TimeSpan.Zero),
            new TerminalPanelViewModel(Terminals, new InlineDispatcher(), NullLogger<TerminalPanelViewModel>.Instance),
            new ClaudePanelViewModel(new Claude.FakeAgentSessions(Agent), new Claude.FakeAgentAccounts(), editor, new InlineDispatcher(), ClaudeStates),
            new Csharp.Editor.App.Features.Tests.TestsPanelViewModel(TestSession, new InlineDispatcher()),
            Clipboard,
            urls: Urls,
            runBar: new Csharp.Editor.App.Features.Running.RunBarViewModel(RunLocator(), new Csharp.Editor.App.Features.Running.InMemoryRunSelectionStore()),
            runPanel: new Csharp.Editor.App.Features.Running.RunPanelViewModel(RunProcesses, new InlineDispatcher(), NullLogger<Csharp.Editor.App.Features.Running.RunPanelViewModel>.Instance) { Dotnet = () => "/sdk/dotnet" },
            builds: new Csharp.Editor.App.Features.Running.BuildRunner(new Csharp.Editor.Protocol.Dotnet.SolutionBuilder(DotnetCli), new InlineDispatcher()));
    }

    private Csharp.Editor.Debugging.Running.IRunnableProjectLocator RunLocator()
    {
        var locator = Substitute.For<Csharp.Editor.Debugging.Running.IRunnableProjectLocator>();
        locator.FindAsync(Arg.Any<string?>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<IReadOnlyList<Csharp.Editor.Core.Running.RunnableProject>>([.. Runnables]));
        return locator;
    }

    public async ValueTask DisposeAsync()
    {
        Keymaps.Dispose();
        await _metrics.DisposeAsync();
        await _diagnostics.DisposeAsync();
        await _sync.DisposeAsync();
        Directory.Delete(Root, recursive: true);
    }

    internal sealed class InMemoryRecentStore : IRecentSolutionsStore
    {
        public RecentSolutionList Saved { get; set; } = RecentSolutionList.Empty;

        public Task<RecentSolutionList> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Saved);

        public Task SaveAsync(RecentSolutionList list, CancellationToken cancellationToken)
        {
            Saved = list;
            return Task.CompletedTask;
        }
    }

    internal sealed class InMemoryClaudeStore : IClaudeStore
    {
        public ClaudeSolutionState Saved { get; set; } = ClaudeSolutionState.Empty;

        public Task<ClaudeSolutionState> LoadAsync(string root, CancellationToken cancellationToken) => Task.FromResult(Saved);

        public Task SaveAsync(string root, ClaudeSolutionState state, CancellationToken cancellationToken)
        {
            Saved = state;
            return Task.CompletedTask;
        }
    }

    internal sealed class InMemoryLayoutStore : ILayoutStore
    {
        public LayoutState Saved { get; set; } = LayoutState.Default;

        public Task<LayoutState> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Saved);

        public Task SaveAsync(LayoutState state, CancellationToken cancellationToken)
        {
            Saved = state;
            return Task.CompletedTask;
        }
    }

    internal sealed class FakeDialogs : IDialogService
    {
        public SaveChoice SaveChoice { get; set; } = SaveChoice.Discard;

        public Task<string?> PickSolutionAsync() => Task.FromResult<string?>(null);

        public Task<string?> PickFolderAsync() => Task.FromResult<string?>(null);

        public Task<SaveChoice> AskSaveChangesAsync(string message) => Task.FromResult(SaveChoice);

        public bool ConfirmChoice { get; set; } = true;

        public List<string> Confirmations { get; } = [];

        public Task<bool> ConfirmAsync(string title, string message, string detail, string confirm)
        {
            Confirmations.Add($"{message} {detail}");
            return Task.FromResult(ConfirmChoice);
        }

        public SettingsViewModel? SettingsShown { get; private set; }

        public void ShowSettings(SettingsViewModel settings) => SettingsShown = settings;

        public Task ShowAboutAsync() => Task.CompletedTask;

        public string? KeymapSource { get; set; }

        public bool ApplyKeymapImport { get; set; } = true;

        public Csharp.Editor.App.Features.Commands.Import.KeymapImportPreview? KeymapPreview { get; private set; }

        public Task<string?> PickKeymapSourceAsync(IReadOnlyList<Csharp.Editor.App.Features.Commands.Import.KeymapSource> found) => Task.FromResult(KeymapSource);

        public Task<Csharp.Editor.App.Features.Commands.Import.KeymapImportReport?> ConfirmKeymapImportAsync(Csharp.Editor.App.Features.Commands.Import.KeymapImportPreview preview)
        {
            KeymapPreview = preview;
            return Task.FromResult(ApplyKeymapImport ? preview.Converted ?? preview.Original : null);
        }
    }

    internal sealed class InlineDispatcher : IUiDispatcher
    {
        public void Post(Action action) => action();
    }
}