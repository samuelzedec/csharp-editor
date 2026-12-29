using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Database;
using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.App.Features.Explorer;
using Csharp.Editor.App.Features.Problems;
using Csharp.Editor.App.Features.Settings;
using Csharp.Editor.App.Features.StatusBar;
using Csharp.Editor.App.Features.Terminal;
using Csharp.Editor.App.Features.Welcome;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.Protocol.Roslyn;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.App.Features.Shell;

internal sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly ILanguageServerHost _host;
    private readonly IUiDispatcher _ui;
    private readonly Csharp.Editor.Protocol.Lsp.Restore.RestoreFeature? _restore;
    private bool _restoring;
    private readonly IDialogService _dialogs;
    private readonly ILogger<MainWindowViewModel> _logger;
    private readonly CommandRegistry _commands;
    private readonly KeymapProvider _keymaps;
    private readonly ExternalTerminal _terminal;
    private readonly SettingsService _settings;
    private readonly Infrastructure.Metrics.MetricsLog _metrics;
    private long? _openTimestamp;
    private string? _openedPath;
    private readonly SettingsViewModel _settingsPanel;
    private readonly IFocusedText? _focusedText;
    private readonly IClipboardText? _clipboard;
    private readonly IUrlLauncher? _urls;

    public MainWindowViewModel(
        ILanguageServerHost host,
        IUiDispatcher ui,
        IDialogService dialogs,
        CommandRegistry commands,
        KeymapProvider keymaps,
        ExternalTerminal terminal,
        SettingsService settings,
        Csharp.Editor.Protocol.Lsp.Diagnostics.DiagnosticsFeature diagnostics,
        Infrastructure.Metrics.MetricsLog metrics,
        SettingsViewModel settingsPanel,
        WelcomeViewModel welcome,
        EditorWorkspaceViewModel editor,
        ExplorerViewModel explorer,
        ProblemsViewModel problems,
        StatusBarViewModel statusBar,
        ILogger<MainWindowViewModel> logger,
        Layout.ToolWindowsViewModel toolWindows,
        TerminalPanelViewModel terminalPanel,
        Claude.ClaudePanelViewModel claude,
        Tests.TestsPanelViewModel tests,
        IClipboardText? clipboard = null,
        IFocusedText? focusedText = null,
        Csharp.Editor.Protocol.Lsp.Restore.RestoreFeature? restore = null,
        IUrlLauncher? urls = null,
        Tests.TestMarkersService? testMarkers = null,
        Infrastructure.ShellEnvironment? shellEnvironment = null,
        DatabaseViewModel? database = null,
        SqlConsoles? consoles = null,
        Database.Agent.AgentDatabases? agentDatabases = null,
        Search.ISearchHistoryStore? searchHistory = null,
        Toasts.ToastCenter? toasts = null,
        Running.RunBarViewModel? runBar = null,
        Running.RunPanelViewModel? runPanel = null,
        Running.BuildRunner? builds = null,
        Debugging.DebugPanelViewModel? debugPanel = null)
    {
        QuickPick = new Search.QuickPickViewModel(
            commands,
            keymaps,
            searchHistory ?? new Search.InMemorySearchHistoryStore(),
            ui,
            new Search.QuickPickSources(
                () => IsSolutionOpen ? Explorer?.Target : null,
                () => Editor?.ActiveTab?.FilePath,
                (query, cancellationToken) => Editor!.SymbolsAsync(query, cancellationToken),
                async (path, position) => await Editor!.OpenAsync(path, position)));
        Toasts = toasts ?? new Toasts.ToastCenter(ui);
        RunBar = runBar ?? new Running.RunBarViewModel(new Running.NoRunnableProjects(), new Running.InMemoryRunSelectionStore());
        RunPanel = runPanel ?? new Running.RunPanelViewModel(new Csharp.Editor.Terminal.Sessions.PtyTerminalLauncher(), ui, Microsoft.Extensions.Logging.Abstractions.NullLogger<Running.RunPanelViewModel>.Instance);
        _builds = builds ?? new Running.BuildRunner(new Csharp.Editor.Protocol.Dotnet.SolutionBuilder(), ui);
        DebugPanel = debugPanel ?? new Debugging.DebugPanelViewModel(
            new Csharp.Editor.Debugging.Adapter.SharpDbgLauncher(),
            new Csharp.Editor.Terminal.Sessions.PtyTerminalLauncher(),
            new Debugging.BreakpointsViewModel(new Debugging.InMemoryBreakpointStore(), editor),
            ui,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Debugging.DebugPanelViewModel>.Instance);
        _testMarkers = testMarkers;
        _shellEnvironment = shellEnvironment;
        (_restore, _urls) = (restore, urls);
        (ToolWindows, Claude, Tests) = (toolWindows, claude, tests);
        (Database, Consoles) = (database, consoles);
        (Terminal, _clipboard) = (terminalPanel, clipboard);
        toolWindows.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Layout.ToolWindowsViewModel.SideBarOrder))
                ApplySideBarOrder();

            SyncSideBar();
            if (e.PropertyName == nameof(Layout.ToolWindowsViewModel.IsTerminalVisible))
                _commands?.RefreshAvailability();

            if (e.PropertyName == nameof(Layout.ToolWindowsViewModel.IsTerminalVisible) && toolWindows.IsTerminalVisible)
                Terminal.Show();

            if (e.PropertyName == nameof(Layout.ToolWindowsViewModel.IsRunVisible) && toolWindows.IsRunVisible)
                RunPanel.Show();

            if (e.PropertyName == nameof(Layout.ToolWindowsViewModel.IsDebugVisible) && toolWindows.IsDebugVisible)
                DebugPanel.Show();

            if (e.PropertyName == nameof(Layout.ToolWindowsViewModel.IsTestsVisible) && toolWindows.IsTestsVisible && !_showingTestsForRun)
                _ = Tests.EnsureLoadedAsync();
        };
        _focusedText = focusedText;
        (_host, _ui, _dialogs, _logger) = (host, ui, dialogs, logger);
        (_commands, _keymaps, _terminal) = (commands, keymaps, terminal);
        RunBar.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Running.RunBarViewModel.HasConfigurations))
                _commands.RefreshAvailability();
        };
        (_settings, _settingsPanel) = (settings, settingsPanel);
        settings.Changed += ApplySettings;
        keymaps.Changed += () => _ui.Post(OnKeymapChanged);
        (Welcome, Editor, Explorer, Problems, StatusBar) = (welcome, editor, explorer, problems, statusBar);
        editor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditorWorkspaceViewModel.ActiveTab) && editor.ActiveTab is { } tab)
                QuickPick.RecordFile(tab.FilePath);
        };

        _metrics = metrics;
        _host.StatusChanged += status => _ui.Post(() => StatusBar.Status = status);
        _host.ProjectsInitialized += elapsed =>
        {
            _ui.Post(() =>
            {
                _testMarkers?.RefreshAll();
                ReloadRunBar();
            });
            metrics.Record("solution.projects_initialized", elapsed.TotalMilliseconds, "ms");
            _ = SampleMemoryAsync();
        };
        _host.ProgressChanged += progress => _ui.Post(() => StatusBar.ApplyProgress(progress));
        Problems.SummaryChanged += StatusBar.ApplyDiagnostics;
        diagnostics.DiagnosticsChanged += (uri, items) => _ui.Post(() => ApplyDiagnostics(uri, items));

        RegisterCommands();
        RegisterClaudeCommands();
        RegisterDatabaseCommands();
        RegisterConsoleCommands();
        WireDatabase();
        WireConsoles();
        WireAgentDatabases(agentDatabases);
        claude.AvailabilityChanged += _commands.RefreshAvailability;
        claude.SendCommand = _commands.Command(CommandIds.ClaudeSend);
        claude.CloseCommand = _commands.Command(CommandIds.ClaudeToggle);
        claude.StopCommand = _commands.Command(CommandIds.ClaudeStop);
        claude.NewSessionCommand = _commands.Command(CommandIds.ClaudeNewSession);
        claude.OpenInTerminalCommand = _commands.Command(CommandIds.ClaudeOpenInTerminal);
        Editor.AcceptReview = _commands.Command(CommandIds.ClaudeAcceptEdit);
        Editor.RejectReview = _commands.Command(CommandIds.ClaudeRejectEdit);
        Editor.CommentReview = _commands.Command(CommandIds.ClaudeRequestChange);
        Editor.FixProblem = _commands.Command(CommandIds.ClaudeFixProblem);
        Problems.FixProblem = _commands.Command(CommandIds.ClaudeFixProblem);
        Welcome.OpenSolution = _commands.Command(CommandIds.SolutionOpen);
        Welcome.OpenFolder = _commands.Command(CommandIds.SolutionOpenFolder);
        Welcome.OpenTerminal = _commands.Command(CommandIds.TerminalOpenExternal);
        Welcome.OpenSettings = _commands.Command(CommandIds.SettingsOpen);
        StatusBar.OpenIndentationSettings = new ParameterCommand(_commands.Command(CommandIds.SettingsOpen), SettingsSection.Editor);
        Welcome.OpenRecent = _commands.Command(CommandIds.WelcomeOpenSelected);
        Welcome.RemoveRecent = _commands.Command(CommandIds.WelcomeRemoveRecent);
        Explorer.OpenInTerminal = _commands.Command(CommandIds.TerminalOpenExternal);
        Editor.CloseTab = _commands.Command(CommandIds.EditorCloseTab);
        Editor.SetMarkdownMode = _commands.Command(CommandIds.MarkdownSetMode);
        Editor.GoToDefinition = _commands.Command(CommandIds.EditorGoToDefinition);
        Terminal.Restart = _commands.Command(CommandIds.TerminalRestart);
        Terminal.SelectTab = _commands.Command(CommandIds.TerminalSelect);
        Terminal.OpenLink = _commands.Command(CommandIds.TerminalOpenLink);
        Terminal.CloseTab = _commands.Command(CommandIds.TerminalClose);
        Terminal.NewCommand = _commands.Command(CommandIds.TerminalNew);
        Terminal.SplitCommand = _commands.Command(CommandIds.TerminalSplit);
        Terminal.Emptied += () => ToolWindows.IsTerminalVisible = false;

        // Dividir, fechar, copiar e renomear dependem da aba e do terminal ativos.
        Terminal.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(TerminalPanelViewModel.ActiveTab) or nameof(TerminalPanelViewModel.Active) or nameof(TerminalPanelViewModel.CanSplit))
                _commands.RefreshAvailability();
        };

        WireExplorerCommands();
        WireTests();
        WireRunning();
        WireDebugging();
        Problems.NavigateRequested += (uri, position) =>
        {
            if (uri.ToFilePath() is { IsSuccess: true } file)
                _ = OpenFileAsync(file.Value, position);
        };
        Editor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditorWorkspaceViewModel.ActiveTab))
                OnActiveTabChanged();
        };
    }

    private EditorDocumentViewModel? _caretSource;

    /// <summary>URL vai para o navegador; arquivo abre no editor na linha e coluna do link (contadas a partir de 1).</summary>
    private async Task OpenTerminalLinkAsync(Csharp.Editor.Terminal.Links.TerminalLink link)
    {
        if (link.Kind == Csharp.Editor.Terminal.Links.TerminalLinkKind.Url)
        {
            if (_urls is not null && Uri.TryCreate(link.Target, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                await _urls.OpenAsync(uri);

            return;
        }

        if (await Terminal.Links.ResolveAsync(link.Target, Terminal.WorkingDirectory) is not { } path)
        {
            _logger.LogDebug("Link do terminal sem arquivo: {Target}", link.Target);
            return;
        }

        var position = new TextPosition(Math.Max(0, (link.Line ?? 1) - 1), Math.Max(0, (link.Column ?? 1) - 1));
        await OpenFileAsync(path, position);
    }

    private async Task OpenFileAsync(string path, TextPosition? position, bool preview = false)
    {
        try
        {
            await Editor.OpenAsync(path, position, preview: preview);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(exception, "Falha ao abrir {Path} no editor", path);
        }
    }

    private void OnActiveTabChanged()
    {
        if (_caretSource is not null)
            _caretSource.PropertyChanged -= OnCaretSourceChanged;

        _caretSource = Editor.ActiveTab;
        if (_caretSource is not null)
            _caretSource.PropertyChanged += OnCaretSourceChanged;

        StatusBar.Caret = _caretSource?.Caret;
        StatusBar.IndentationText = _caretSource?.Indentation.DisplayText;
        _commands.RefreshAvailability();
        if (_caretSource is { } active && IsSolutionOpen)
            _ = Explorer.RevealAsync(active.FilePath);
    }

    private void OnCaretSourceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorDocumentViewModel.Caret))
            StatusBar.Caret = _caretSource?.Caret;
        else if (e.PropertyName == nameof(EditorDocumentViewModel.Indentation))
            StatusBar.IndentationText = _caretSource?.Indentation.DisplayText;
    }

    public WelcomeViewModel Welcome { get; }
    public EditorWorkspaceViewModel Editor { get; }
    public ExplorerViewModel Explorer { get; }
    public ProblemsViewModel Problems { get; }
    public StatusBarViewModel StatusBar { get; }

    /// <summary>Terminal integrado no painel de baixo (Fase 1C, E3).</summary>
    public TerminalPanelViewModel Terminal { get; }

    /// <summary>Painel Testes, no painel de baixo (Fase 1B, E3).</summary>
    public Tests.TestsPanelViewModel Tests { get; }

    /// <summary>Barra de execução, no canto direito da barra de título (Fase 1E, E1).</summary>
    public Running.RunBarViewModel RunBar { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial string? SolutionName { get; private set; }

    [ObservableProperty]
    public partial bool IsSolutionOpen { get; private set; }

    partial void OnIsSolutionOpenChanged(bool value) => _commands.RefreshAvailability();

    /// <summary>Solução passada na linha de comando; sem ela a IDE fica na tela inicial.</summary>
    public string? InitialPath { get; set; }

    /// <summary>
    /// Carrega configurações, keymap e recentes e decide o que abrir (<see cref="StartupTarget"/>);
    /// chamado quando a janela abre.
    /// </summary>
    public async Task InitializeAsync()
    {
        var environment = _shellEnvironment?.StartAsync() ?? Task.CompletedTask;
        await _settings.LoadAsync(CancellationToken.None);
        await _keymaps.LoadAsync(CancellationToken.None);
        await ToolWindows.LoadAsync(CancellationToken.None);
        BuildSideBar();
        await Welcome.LoadAsync(CancellationToken.None);
        if (Database is not null)
            await Database.LoadAsync(CancellationToken.None);

        var (initialPath, behavior, recents) = (InitialPath, _settings.Current.OnStartup, Welcome.Recents);
        var target = await Task.Run(() => StartupTarget.Resolve(initialPath, behavior, recents, path => File.Exists(path) || Directory.Exists(path)));
        await environment;
        if (target.Path is { } path)
            await OpenAsync(path);
        else if (target.Notice is { } notice)
            Welcome.Notification = notice;
    }

    private void ApplySettings(UserSettings settings)
    {
        Explorer.FolderClickMode = settings.FolderClickMode;
        _terminal.Application = settings.TerminalApplication;
        (Terminal.FontFamily, Terminal.FontSize) = (settings.FontFamily, settings.FontSize);
        (RunPanel.FontFamily, RunPanel.FontSize) = (settings.FontFamily, settings.FontSize);
        (DebugPanel.FontFamily, DebugPanel.FontSize) = (settings.FontFamily, settings.FontSize);
        _ = Claude.ApplyAccountsAsync(settings.ClaudeAccounts);
    }

    private Task ToggleWhitespaceAsync() =>
        _settings.UpdateAsync(
            current => current with
            {
                Whitespace = current.Whitespace switch
                {
                    WhitespaceMode.Off => WhitespaceMode.Always,
                    WhitespaceMode.Always => WhitespaceMode.Selection,
                    _ => WhitespaceMode.Off,
                },
            },
            CancellationToken.None);

    public Layout.ToolWindowsViewModel ToolWindows { get; }

    public Claude.ClaudePanelViewModel Claude { get; }

    /// <summary>
    /// Restore manual de todos os projetos pelo servidor; os erros <c>NU*</c> voltam ao painel de
    /// Problemas mesmo com <c>project.assets.json</c> já existente.
    /// </summary>
    public async Task RestoreAsync()
    {
        if (_restore is null || _restoring)
            return;

        _restoring = true;
        _commands.RefreshAvailability();
        Editor.Notice = "Restaurando pacotes…";
        try
        {
            var result = await _restore.RestoreAsync([], CancellationToken.None);
            Editor.Notice = result switch
            {
                { IsFailure: true } => $"Não foi possível restaurar: {result.Error.Message}",
                { Value: true } => null,
                _ => "O restore terminou com erros. Veja o painel de Problemas.",
            };
        }
        finally
        {
            _restoring = false;
            _commands.RefreshAvailability();
        }

        ReloadRunBar();
    }

    /// <summary>
    /// Avalia de novo os executáveis: antes do restore, um projeto de teste parece um <c>Exe</c> comum,
    /// porque é o pacote do framework de teste que define <c>IsTestProject</c>.
    /// </summary>
    private void ReloadRunBar()
    {
        if (IsSolutionOpen && _host.Target is { } target)
            _ = RunBar.LoadAsync(target);
    }

    /// <summary>
    /// Formatar documento (<c>Mod+Alt+L</c>) formata só a seleção quando há uma, como no Rider;
    /// Formatar seleção sem seleção não faz nada.
    /// </summary>
    private Task FormatAsync(bool selectionOnly)
    {
        if (Editor.ActiveTab is not { } tab)
            return Task.CompletedTask;

        Csharp.Editor.Core.Text.TextRange? range = null;
        if (_focusedText?.EditorSelection is { Length: > 0 } selection && ReferenceEquals(selection.Document, tab.Document))
        {
            var start = tab.Document.GetLocation(selection.Start);
            var end = tab.Document.GetLocation(selection.Start + selection.Length);
            range = new Csharp.Editor.Core.Text.TextRange(new(start.Line - 1, start.Column - 1), new(end.Line - 1, end.Column - 1));
        }

        if (selectionOnly && range is null)
            return Task.CompletedTask;

        return Editor.FormatAsync(tab, range);
    }

    /// <summary>Diagnostics novos de um documento (na UI thread): painel, editor e sublinhado do explorer.</summary>
    public void ApplyDiagnostics(Csharp.Editor.Core.Text.DocumentUri uri, IReadOnlyList<Csharp.Editor.Core.Diagnostics.EditorDiagnostic> items)
    {
        Problems.Apply(uri, items);
        if (_openTimestamp is { } openedAt && items.Any(item => item.Severity != Csharp.Editor.Core.Diagnostics.DiagnosticSeverity.Hint))
            _metrics.RecordElapsedOnce($"first-diagnostic:{openedAt}", "solution.first_diagnostic_shown", openedAt);

        Editor.ApplyDiagnostics(uri, items);
        ScheduleErrorRefresh();
    }

    /// <summary>Espera antes de recalcular o sublinhado de erros do explorer (rajadas de diagnostics).</summary>
    public TimeSpan ErrorRefreshDelay { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>Último recálculo agendado (os testes aguardam por ele).</summary>
    public Task ErrorRefresh { get; private set; } = Task.CompletedTask;

    private CancellationTokenSource? _errorRefreshCancellation;

    /// <summary>
    /// Recalcula, com debounce, quais nós do explorer têm erro a partir do mesmo estado do painel de
    /// Problemas: nenhum request ao servidor.
    /// </summary>
    private void ScheduleErrorRefresh()
    {
        _errorRefreshCancellation?.Cancel();
        _errorRefreshCancellation = new CancellationTokenSource();
        ErrorRefresh = RefreshErrorsAsync(_errorRefreshCancellation.Token);
    }

    private async Task RefreshErrorsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(ErrorRefreshDelay, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        var completion = new TaskCompletionSource();
        _ui.Post(() =>
        {
            if (!cancellationToken.IsCancellationRequested)
                Explorer.ApplyErrors(Csharp.Editor.Core.Diagnostics.ErrorIndex.From(Problems.All));

            completion.SetResult();
        });
        await completion.Task;
    }

    /// <summary>Executa um comando do registro sempre com o mesmo parâmetro (ex.: a seção do painel).</summary>
    private sealed class ParameterCommand(System.Windows.Input.ICommand inner, object parameter) : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add => inner.CanExecuteChanged += value;
            remove => inner.CanExecuteChanged -= value;
        }

        public bool CanExecute(object? ignored) => inner.CanExecute(parameter);

        public void Execute(object? ignored) => inner.Execute(parameter);
    }

    private readonly Infrastructure.ShellEnvironment? _shellEnvironment;

    /// <summary>Barra lateral: Explorer em cima; Problemas, Terminal, Testes e Claude embaixo, na ordem salva (Fase 1D, E6).</summary>
    public System.Collections.ObjectModel.ObservableCollection<Layout.SideBarItem> SideBarTop { get; } = [];

    public System.Collections.ObjectModel.ObservableCollection<Layout.SideBarItem> SideBarBottom { get; } = [];

    private static readonly IReadOnlyDictionary<string, string> SideBarIcons = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [CommandIds.ViewToggleExplorer] = "folder",
        [CommandIds.ViewToggleDatabase] = "database",
        [CommandIds.ViewToggleProblems] = "tool-problems",
        [CommandIds.ViewToggleTerminal] = "shell",
        [CommandIds.ViewToggleTests] = "tool-tests",
        [CommandIds.ViewToggleRun] = "tool-run",
        [CommandIds.ViewToggleDebug] = "tool-debug",
        [CommandIds.ViewToggleResults] = "csv",
        [CommandIds.ClaudeToggle] = "tool-claude",
    };

    private Dictionary<string, Layout.SideBarItem> _sideBarItems = new(StringComparer.Ordinal);

    /// <summary>Monta a barra lateral depois do keymap, para o tooltip mostrar o atalho efetivo.</summary>
    private void BuildSideBar()
    {
        Layout.SideBarItem Item(string id, string icon) => new(id, icon, _commands.Command(id), TipOf(id, _commands.TitleOf(id) ?? id));

        _sideBarItems = SideBarIcons
            .Where(pair => pair.Key switch
            {
                CommandIds.ViewToggleDatabase => Database is not null,
                CommandIds.ViewToggleResults => Consoles is not null,
                _ => true,
            })
            .ToDictionary(pair => pair.Key, pair => Item(pair.Key, pair.Value), StringComparer.Ordinal);
        ApplySideBarOrder();
        SideBarSettings = Item(CommandIds.SettingsOpen, "gear");
        Tests.RunAllTip = TipOf(CommandIds.TestsRunAll, _commands.TitleOf(CommandIds.TestsRunAll) ?? Tests.RunAllTip);
        Tests.RunSelectedTip = TipOf(CommandIds.TestsRunSelected, _commands.TitleOf(CommandIds.TestsRunSelected) ?? Tests.RunSelectedTip);
        Tests.DebugSelectedTip = TipOf(CommandIds.TestsDebugSelected, _commands.TitleOf(CommandIds.TestsDebugSelected) ?? Tests.DebugSelectedTip);
        Tests.RunFailedTip = TipOf(CommandIds.TestsRunFailed, _commands.TitleOf(CommandIds.TestsRunFailed) ?? Tests.RunFailedTip);
        Tests.RerunLastTip = TipOf(CommandIds.TestsRerunLast, _commands.TitleOf(CommandIds.TestsRerunLast) ?? Tests.RerunLastTip);
        Tests.CancelTip = TipOf(CommandIds.TestsCancel, _commands.TitleOf(CommandIds.TestsCancel) ?? Tests.CancelTip);
    }

    /// <summary>O keymap mudou (arquivo do usuário salvo): menus, tooltips e aviso dos atalhos ignorados.</summary>
    public event Action? KeymapChanged;

    private const string KeymapNoticePrefix = "Keymap: ";

    private void OnKeymapChanged()
    {
        BuildSideBar();
        var problems = _keymaps.Problems;
        if (problems.Count > 0)
        {
            var notice = $"{KeymapNoticePrefix}{problems.Count} aviso(s). {string.Join(" ", problems.Take(3))}";
            Editor.Notice = notice;
            if (!IsSolutionOpen)
                Welcome.Notification = notice;
        }
        else if (Editor.Notice?.StartsWith(KeymapNoticePrefix, StringComparison.Ordinal) == true)
        {
            Editor.Notice = null;
        }

        KeymapChanged?.Invoke();
    }

    private async Task OpenUserKeymapAsync()
    {
        if (await _keymaps.EnsureUserFileAsync(CancellationToken.None) is { } path)
            await Editor.OpenAsync(path);
    }

    /// <summary>Importa o keymap de outra IDE: escolhe a origem, mostra o relatório e só grava se confirmado.</summary>
    private async Task ImportKeymapAsync()
    {
        var found = await Task.Run(() => Commands.Import.KeymapSources.Detect(Commands.Import.KeymapSources.ConfigRoot()));
        if (await _dialogs.PickKeymapSourceAsync(found) is not { } path)
            return;

        var isMacOS = OperatingSystem.IsMacOS();
        var read = await Task.Run(() => Commands.Import.KeymapSources.Read(path));
        if (read.IsFailure)
        {
            ShowKeymapNotice($"Importar keymap: {read.Error.Message}");
            return;
        }

        var preview = await Task.Run(() => Commands.Import.KeymapImporter.Preview(read.Value, isMacOS));
        if (await _dialogs.ConfirmKeymapImportAsync(preview) is not { } report)
            return;

        await _keymaps.ImportAsync(report, CancellationToken.None);
        ShowKeymapNotice($"Keymap importado de {report.Source}: {report.File.Add?.Count ?? 0} atalho(s) somado(s) e {report.File.Remove?.Count ?? 0} removido(s) do preset.");
    }

    private static Task Run(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    private void ShowKeymapNotice(string notice)
    {
        Editor.Notice = notice;
        if (!IsSolutionOpen)
            Welcome.Notification = notice;
    }

    /// <summary>Texto com o atalho efetivo entre parênteses, quando o comando tem um.</summary>
    private string TipOf(string commandId, string text) => _keymaps.Current?.GestureFor(commandId) is [var stroke] ? $"{text} ({stroke.ToDisplayString(OperatingSystem.IsMacOS())})" : text;

    /// <summary>Command palette, Search Everywhere e arquivos recentes (janela flutuante única).</summary>
    public Search.QuickPickViewModel QuickPick { get; }

    /// <summary>Engrenagem fixa no fim da barra lateral, fora da ordem que o usuário arrasta (Fase 1E, E1).</summary>
    [ObservableProperty]
    public partial Layout.SideBarItem? SideBarSettings { get; private set; }

    private void ApplySideBarOrder()
    {
        void Fill(System.Collections.ObjectModel.ObservableCollection<Layout.SideBarItem> target, IReadOnlyList<string> ids)
        {
            target.Clear();
            foreach (var id in ids)
            {
                if (_sideBarItems.TryGetValue(id, out var item))
                    target.Add(item);
            }
        }

        Fill(SideBarTop, ToolWindows.SideBarOrder.Top);
        Fill(SideBarBottom, ToolWindows.SideBarOrder.Bottom);
        SyncSideBar();
    }

    /// <summary>Item "Restaurar ordem padrão" do menu de contexto da barra lateral.</summary>
    public System.Windows.Input.ICommand SideBarResetOrderCommand => _commands.Command(CommandIds.SideBarResetOrder);

    /// <summary>Um ícone da barra lateral está sendo arrastado (o <c>Esc</c> cancela).</summary>
    public bool IsSideBarDragging { get; private set; }

    /// <summary>O arrasto foi cancelado pelo keymap; a view some com o indicador e devolve o foco.</summary>
    public event Action? SideBarDragCanceled;

    public void BeginSideBarDrag() => IsSideBarDragging = true;

    /// <summary>Solta o ícone na fenda <paramref name="index"/> do grupo; a nova ordem é salva em <c>layout.json</c>.</summary>
    public void DropSideBarItem(string commandId, Layout.SideBarGroup group, int index)
    {
        if (!IsSideBarDragging)
            return;

        IsSideBarDragging = false;
        ToolWindows.MoveSideBarItem(commandId, group, OrderIndexOf(group, index));
    }

    /// <summary>
    /// Fenda contada nos ícones visíveis para a posição na ordem salva, que também guarda ferramentas sem ícone
    /// nesta execução (o banco sem o servidor de dados): soltar no fim fica depois do último ícone visível.
    /// </summary>
    private int OrderIndexOf(Layout.SideBarGroup group, int index)
    {
        var (visible, order) = (group == Layout.SideBarGroup.Top ? SideBarTop : SideBarBottom, ToolWindows.SideBarOrder[group]);
        if (index >= 0 && index < visible.Count)
            return order.ToList().IndexOf(visible[index].CommandId);

        return visible.Count == 0 ? order.Count : order.ToList().IndexOf(visible[^1].CommandId) + 1;
    }

    public void CancelSideBarDrag()
    {
        if (!IsSideBarDragging)
            return;

        IsSideBarDragging = false;
        SideBarDragCanceled?.Invoke();
    }

    private void SyncSideBar()
    {
        foreach (var item in SideBarTop.Concat(SideBarBottom))
        {
            item.IsActive = item.CommandId switch
            {
                CommandIds.ViewToggleExplorer => ToolWindows.IsExplorerVisible && !ToolWindows.IsDatabaseView,
                CommandIds.ViewToggleDatabase => ToolWindows.IsExplorerVisible && ToolWindows.IsDatabaseView,
                CommandIds.ViewToggleProblems => ToolWindows.IsProblemsVisible,
                CommandIds.ViewToggleTerminal => ToolWindows.IsTerminalVisible,
                CommandIds.ViewToggleTests => ToolWindows.IsTestsVisible,
                CommandIds.ViewToggleResults => ToolWindows.IsResultsVisible,
                CommandIds.ViewToggleRun => ToolWindows.IsRunVisible,
                CommandIds.ViewToggleDebug => ToolWindows.IsDebugVisible,
                CommandIds.ClaudeToggle => ToolWindows.IsClaudeVisible,
                _ => false,
            };
        }
    }

    /// <summary>Pedido de sair (menu ou <c>Mod+Q</c>); a janela fecha pelo caminho normal, com confirmação.</summary>
    public event Action? QuitRequested;

    private void RegisterTextCommand(string id, string title, TextEditAction action) =>
        _commands.Register(
            id,
            title,
            _ =>
            {
                _focusedText?.Execute(action);
                return Task.CompletedTask;
            },
            _ => _focusedText?.CanExecute(action) == true);

    private void RegisterClaudeCommands()
    {
        void Register(string id, string title, Func<Task> execute, Func<bool> canExecute) =>
            _commands.Register(id, title, _ => execute(), _ => canExecute());

        void RegisterReview(string id, string title, Action execute) =>
            Register(id, title, () =>
            {
                execute();
                return Task.CompletedTask;
            }, () => Claude.Reviews.Current is not null);

        Register(CommandIds.ClaudeToggle, "Claude", () =>
        {
            ToolWindows.IsClaudeVisible = !ToolWindows.IsClaudeVisible;
            if (ToolWindows.IsClaudeVisible)
                Claude.RequestFocus();

            return Task.CompletedTask;
        }, () => IsSolutionOpen);
        Register(CommandIds.ClaudeAskSelection, "Perguntar ao Claude sobre a seleção", () =>
        {
            ToolWindows.IsClaudeVisible = true;
            Claude.RequestFocus();
            return Task.CompletedTask;
        }, () => IsSolutionOpen);
        _commands.Register(
            CommandIds.ClaudeFixProblem,
            "Corrigir com Claude",
            parameter =>
            {
                if ((parameter as EditorDiagnostic ?? Editor.ActiveTab?.ProblemAtCaret) is not { } problem)
                {
                    Editor.Notice = "Nenhum erro ou aviso na linha do cursor.";
                    return Task.CompletedTask;
                }

                ToolWindows.IsClaudeVisible = true;
                return Claude.FixAsync(problem);
            },
            _ => IsSolutionOpen);
        Register(CommandIds.ClaudeSend, "Enviar mensagem ao Claude", Claude.SendAsync, () => Claude.IsReady);
        Register(CommandIds.ClaudeStop, "Parar o Claude", Claude.StopAsync, () => Claude.IsRunning);
        Register(CommandIds.ClaudeNewSession, "Nova conversa com o Claude", Claude.NewSessionAsync, () => Claude.IsReady);
        Register(CommandIds.ClaudeCloseConversation, "Fechar conversa do Claude", Claude.CloseActiveTabAsync, () => Claude.IsReady);
        Register(CommandIds.ClaudeNextConversation, "Próxima conversa do Claude", () =>
        {
            Claude.SelectNextTab();
            return Task.CompletedTask;
        }, () => Claude.Tabs.Count > 1);
        Register(CommandIds.ClaudePreviousConversation, "Conversa anterior do Claude", () =>
        {
            Claude.SelectPreviousTab();
            return Task.CompletedTask;
        }, () => Claude.Tabs.Count > 1);
        _commands.Register(CommandIds.ClaudeOpenInTerminal, "Abrir Claude no terminal", _ => OpenClaudeInTerminalAsync(), _ => IsSolutionOpen);
        RegisterReview(CommandIds.ClaudeAcceptEdit, "Aceitar edição do Claude", Claude.Reviews.Accept);
        RegisterReview(CommandIds.ClaudeRejectEdit, "Rejeitar edição do Claude", Claude.Reviews.Reject);
        RegisterReview(CommandIds.ClaudeRequestChange, "Pedir ajuste na edição do Claude", Claude.Reviews.ToggleComment);
    }

    private void RegisterCommands()
    {
        RegisterExplorerCommands();
        RegisterTestCommands();
        RegisterRunCommands();
        RegisterDebugCommands();
        _commands.Register(CommandIds.RunSelectConfiguration, "Escolher configuração de execução…", _ => Run(RunBar.OpenSelector), _ => IsSolutionOpen && RunBar.HasConfigurations);
        _commands.Register(CommandIds.ViewToggleExplorer, "Explorer", _ =>
        {
            ToolWindows.ToggleExplorer();
            return Task.CompletedTask;
        }, _ => IsSolutionOpen);
        _commands.Register(CommandIds.ViewToggleProblems, "Problemas", _ =>
        {
            ToolWindows.ToggleProblems();
            return Task.CompletedTask;
        }, _ => IsSolutionOpen);
        _commands.Register(CommandIds.SideBarResetOrder, "Restaurar ordem padrão da barra lateral", _ => Run(ToolWindows.ResetSideBarOrder), _ => IsSolutionOpen);
        _commands.Register(CommandIds.SideBarCancelDrag, "Cancelar o arrasto do ícone da barra lateral", _ => Run(CancelSideBarDrag), _ => IsSideBarDragging);
        _commands.Register(CommandIds.ViewToggleTerminal, "Terminal", _ =>
        {
            ToolWindows.ToggleTerminal();
            return Task.CompletedTask;
        }, _ => IsSolutionOpen);
        _commands.Register(
            CommandIds.TerminalCopy,
            "Copiar do terminal",
            _ => _clipboard is null || FocusedTerminal is not { } active ? Task.CompletedTask : active.CopyAsync(_clipboard),
            _ => FocusedTerminal?.HasSelection == true);
        _commands.Register(
            CommandIds.TerminalPaste,
            "Colar no terminal",
            _ => _clipboard is null || FocusedTerminal is not { } active ? Task.CompletedTask : active.PasteAsync(_clipboard),
            _ => FocusedTerminal?.Session is { HasExited: false });
        _commands.Register(
            CommandIds.TerminalRestart,
            "Reiniciar o terminal",
            _ => Terminal.Active?.RestartAsync() ?? Task.CompletedTask,
            _ => IsSolutionOpen && Terminal.Active is not null);
        _commands.Register(
            CommandIds.TerminalOpenLink,
            "Abrir link do terminal",
            parameter => parameter is Csharp.Editor.Terminal.Links.TerminalLink link ? OpenTerminalLinkAsync(link) : Task.CompletedTask,
            parameter => parameter is Csharp.Editor.Terminal.Links.TerminalLink && IsSolutionOpen);
        _commands.Register(CommandIds.TerminalNew, "Novo terminal", _ =>
        {
            if (ToolWindows.IsTerminalVisible)
                Terminal.NewTab();
            else
                ToolWindows.ToggleTerminal();

            return Task.CompletedTask;
        }, _ => IsSolutionOpen);
        _commands.Register(CommandIds.TerminalSplit, "Dividir terminal", _ =>
        {
            Terminal.Split();
            return Task.CompletedTask;
        }, _ => IsSolutionOpen && ToolWindows.IsTerminalVisible && Terminal.CanSplit);
        _commands.Register(
            CommandIds.TerminalClose,
            "Fechar terminal",
            parameter => parameter is TerminalInstanceViewModel instance ? Terminal.CloseAsync(instance) : Terminal.CloseActiveAsync(),
            parameter => parameter is TerminalInstanceViewModel || (ToolWindows.IsTerminalVisible && Terminal.Active is not null));
        _commands.Register(
            CommandIds.TerminalSelect,
            "Selecionar terminal",
            parameter =>
            {
                if (parameter is TerminalInstanceViewModel instance)
                    Terminal.ActivatePane(instance);

                return Task.CompletedTask;
            },
            parameter => parameter is TerminalInstanceViewModel);
        _commands.Register(CommandIds.TerminalRename, "Renomear terminal", _ =>
        {
            Terminal.BeginRename();
            return Task.CompletedTask;
        }, _ => ToolWindows.IsTerminalVisible && Terminal.Active is not null);
        _commands.Register(CommandIds.TerminalRenameConfirm, "Confirmar nome do terminal", _ =>
        {
            Terminal.Renaming?.ConfirmRename();
            Terminal.Active?.RequestFocus();
            return Task.CompletedTask;
        }, _ => Terminal.Renaming is not null);
        _commands.Register(CommandIds.TerminalRenameCancel, "Cancelar nome do terminal", _ =>
        {
            Terminal.Renaming?.CancelRename();
            Terminal.Active?.RequestFocus();
            return Task.CompletedTask;
        }, _ => Terminal.Renaming is not null);
        _commands.Register(CommandIds.AppAbout, "Sobre o Csharp.Editor", _ => _dialogs.ShowAboutAsync());
        _commands.Register(CommandIds.AppQuit, "Sair", _ =>
        {
            QuitRequested?.Invoke();
            return Task.CompletedTask;
        });
        _commands.Register(
            CommandIds.SolutionOpenRecent,
            "Abrir recente",
            parameter => parameter is string path ? OpenRecentAsync(path) : Task.CompletedTask,
            parameter => parameter is string);
        _commands.Register(CommandIds.EditorSaveAll, "Salvar tudo", _ => Editor.SaveAllAsync(), _ => Editor.Tabs.Count > 0);
        _commands.Register(
            CommandIds.EditorToggleComment,
            "Comentar linha",
            _ =>
            {
                if (_focusedText?.EditorSelection is { } selection)
                    Editor.ToggleComment(selection);

                return Task.CompletedTask;
            },
            _ => Editor.ActiveTab is { } tab && CommentSyntax.ForExtension(tab.Extension) is not null);
        _commands.Register(
            CommandIds.ToolsRestore,
            "Restaurar pacotes",
            _ => RestoreAsync(),
            _ => _restore is not null && IsSolutionOpen && !_restoring);
        _commands.Register(
            CommandIds.MarkdownTogglePreview,
            "Alternar pré-visualização do Markdown",
            _ =>
            {
                Editor.CycleMarkdownMode();
                return Task.CompletedTask;
            },
            _ => Editor.ActiveTab?.Markdown is not null);
        _commands.Register(
            CommandIds.MarkdownSetMode,
            "Modo da aba Markdown",
            parameter =>
            {
                if (parameter is Markdown.MarkdownMode mode)
                    Editor.ChangeMarkdownMode(mode);

                return Task.CompletedTask;
            },
            parameter => parameter is Markdown.MarkdownMode && Editor.ActiveTab?.Markdown is not null);
        _commands.Register(
            CommandIds.CodeQuickActions,
            "Ações rápidas",
            _ => Editor.QuickActions?.RequestAsync() ?? Task.CompletedTask,
            _ => Editor.ActiveTab is { LanguageId: not null, Review: null } && Editor.QuickActions is not null);
        _commands.Register(
            CommandIds.CodeRename,
            "Renomear…",
            _ => Editor.Rename?.StartAsync() ?? Task.CompletedTask,
            _ => Editor.ActiveTab is { LanguageId: not null, Review: null } && Editor.Rename is not null);
        _commands.Register(CommandIds.RenameConfirm, "Confirmar rename", _ => Editor.Rename?.ConfirmAsync() ?? Task.CompletedTask, _ => Editor.Rename?.IsActive == true);
        _commands.Register(
            CommandIds.RenameCancel,
            "Cancelar rename",
            _ =>
            {
                Editor.Rename?.Cancel();
                return Task.CompletedTask;
            },
            _ => Editor.Rename?.IsActive == true);
        _commands.Register(
            CommandIds.CodeFormatDocument,
            "Formatar documento",
            _ => FormatAsync(selectionOnly: false),
            _ => Editor.ActiveTab is { LanguageId: not null, Review: null });
        _commands.Register(
            CommandIds.CodeFormatSelection,
            "Formatar seleção",
            _ => FormatAsync(selectionOnly: true),
            _ => Editor.ActiveTab is { LanguageId: not null, Review: null });
        RegisterTextCommand(CommandIds.EditUndo, "Desfazer", TextEditAction.Undo);
        RegisterTextCommand(CommandIds.EditRedo, "Refazer", TextEditAction.Redo);
        RegisterTextCommand(CommandIds.EditCut, "Recortar", TextEditAction.Cut);
        RegisterTextCommand(CommandIds.EditCopy, "Copiar", TextEditAction.Copy);
        RegisterTextCommand(CommandIds.EditPaste, "Colar", TextEditAction.Paste);
        _commands.Register(CommandIds.SettingsOpen, "Configurações", parameter =>
        {
            _settingsPanel.RequestSection(parameter is SettingsSection section ? section : SettingsSection.General);
            _dialogs.ShowSettings(_settingsPanel);
            return Task.CompletedTask;
        });
        _commands.Register(CommandIds.CommandsPalette, "Mostrar todas as ações…", _ => QuickPick.OpenAsync(Search.QuickPickMode.Palette));
        _commands.Register(CommandIds.SearchEverywhere, "Buscar em tudo…", _ => QuickPick.OpenAsync(Search.QuickPickMode.Everywhere), _ => IsSolutionOpen);
        _commands.Register(CommandIds.SearchFiles, "Buscar arquivo…", _ => QuickPick.OpenAsync(Search.QuickPickMode.Everywhere, Search.QuickPickTab.Files), _ => IsSolutionOpen);
        _commands.Register(CommandIds.SearchSymbols, "Buscar símbolo…", _ => QuickPick.OpenAsync(Search.QuickPickMode.Everywhere, Search.QuickPickTab.Symbols), _ => IsSolutionOpen);
        _commands.Register(CommandIds.FilesRecent, "Arquivos recentes…", _ => QuickPick.OpenAsync(Search.QuickPickMode.RecentFiles), _ => IsSolutionOpen);
        _commands.Register(CommandIds.QuickPickNext, "Próximo resultado", _ => Run(() => QuickPick.Move(1)), _ => QuickPick.IsOpen);
        _commands.Register(CommandIds.QuickPickPrevious, "Resultado anterior", _ => Run(() => QuickPick.Move(-1)), _ => QuickPick.IsOpen);
        _commands.Register(CommandIds.QuickPickAccept, "Abrir resultado", _ => QuickPick.AcceptAsync(), _ => QuickPick.IsOpen);
        _commands.Register(CommandIds.QuickPickClose, "Fechar busca", _ => Run(QuickPick.Close), _ => QuickPick.IsOpen);
        _commands.Register(CommandIds.QuickPickNextTab, "Próxima aba da busca", _ => Run(() => QuickPick.MoveTab(1)), _ => QuickPick.IsOpen);
        _commands.Register(CommandIds.QuickPickPreviousTab, "Aba anterior da busca", _ => Run(() => QuickPick.MoveTab(-1)), _ => QuickPick.IsOpen);
        _commands.Register(CommandIds.KeymapImport, "Importar keymap…", _ => ImportKeymapAsync(), _ => _keymaps.UserFilePath is not null);
        _commands.Register(CommandIds.KeymapOpenUserFile, "Abrir keymap do usuário", _ => OpenUserKeymapAsync(), _ => IsSolutionOpen && _keymaps.UserFilePath is not null);
        _commands.Register(CommandIds.ViewToggleWhitespace, "Alternar espaços em branco (nunca, sempre, seleção)", _ => ToggleWhitespaceAsync());
        _commands.Register(CommandIds.SolutionOpen, "Abrir solução…", _ => OpenSolutionDialogAsync());
        _commands.Register(CommandIds.SolutionOpenFolder, "Abrir pasta…", _ => OpenFolderDialogAsync());
        _commands.Register(CommandIds.SolutionClose, "Fechar solução", _ => CloseSolutionAsync(), _ => IsSolutionOpen);
        _commands.Register(CommandIds.TerminalOpenExternal, "Abrir no terminal", parameter => OpenTerminalAsync(parameter as string));
        _commands.Register(CommandIds.ExplorerToggleView, "Alternar modo do explorer", _ => Explorer.ToggleViewAsync(), _ => IsSolutionOpen);
        _commands.Register(
            CommandIds.EditorGoToDefinition,
            "Ir para definição",
            parameter => Editor.GoToDefinitionAsync(parameter as TextPosition?),
            _ => Editor.ActiveTab is { LanguageId: not null });
        _commands.Register(
            CommandIds.EditorTriggerCompletion,
            "Completar código",
            _ =>
            {
                Editor.RequestCompletion();
                return Task.CompletedTask;
            },
            _ => Editor.ActiveTab is { } document && Editor.CanComplete(document));
        _commands.Register(CommandIds.EditorSave, "Salvar", _ => Editor.SaveAsync(), _ => Editor.ActiveTab is not null);
        _commands.Register(
            CommandIds.EditorCloseTab,
            "Fechar aba",
            parameter => Editor.CloseItemAsync(parameter as WorkspaceTab),
            parameter => parameter is WorkspaceTab || Editor.ActiveItem is not null);
        _commands.Register(
            CommandIds.ExplorerRevealActiveFile,
            "Selecionar arquivo atual no explorer",
            _ => Editor.ActiveTab is { } active ? Explorer.RevealAsync(active.FilePath) : Task.CompletedTask,
            _ => IsSolutionOpen && Editor.ActiveTab is not null);
        _commands.Register(CommandIds.ExplorerActivate, "Abrir item do explorer", _ => Explorer.ActivateAsync(null), _ => IsSolutionOpen);
        _commands.Register(
            CommandIds.WelcomeOpenSelected,
            "Abrir solução recente",
            parameter => (parameter as RecentItemViewModel ?? Welcome.ItemToOpen) is { } item ? OpenAsync(item.Path) : Task.CompletedTask,
            _ => !IsSolutionOpen);
        _commands.Register(
            CommandIds.WelcomeRemoveRecent,
            "Remover dos recentes",
            parameter => parameter is RecentItemViewModel item ? Welcome.RemoveAsync(item, CancellationToken.None) : Task.CompletedTask,
            _ => !IsSolutionOpen);
    }

    /// <summary>
    /// Claude Code interativo numa aba do terminal integrado, na raiz da solução: entrar na conta e usar o que
    /// o painel não cobre. Usa a conta escolhida no painel; sem conta, o executável que o painel acharia, e
    /// sem ele o <c>claude</c> do PATH.
    /// </summary>
    public async Task OpenClaudeInTerminalAsync()
    {
        var account = Claude.Account?.Command;
        var found = await Task.Run(() => Csharp.Editor.Protocol.Agent.ClaudeLocator.Find(account));
        var executable = found.IsSuccess ? found.Value : null;
        Terminal.NewTab(Features.Claude.ClaudeTerminalCommand.TabTitle, shell => Features.Claude.ClaudeTerminalCommand.For(shell, executable));
        if (!ToolWindows.IsTerminalVisible)
            ToolWindows.ToggleTerminal();
    }

    /// <summary>
    /// Pasta do terminal: a informada (item do explorer ou recente), senão a da solução aberta,
    /// senão a do recente selecionado na tela inicial, senão a pasta do usuário.
    /// </summary>
    public async Task OpenTerminalAsync(string? directory)
    {
        directory ??= IsSolutionOpen && _host.Target is { } target
            ? target.RootDirectory
            : Welcome.SelectedItem?.Directory ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var opened = await _terminal.OpenAsync(directory, CancellationToken.None);
        if (opened.IsFailure)
        {
            _logger.LogWarning("Falha ao abrir o terminal em {Directory}: {Reason}", directory, opened.Error.Message);
            Welcome.Notification = opened.Error.Message;
        }
    }

    /// <summary>Só o nome da solução ou pasta aberta (ex.: <c>Lup</c>); sem nada aberto, <c>Workspace</c>.</summary>
    public string Title => SolutionName ?? "Workspace";

    /// <summary>Memória da UI com a solução aberta, depois de a carga assentar.</summary>
    private async Task SampleMemoryAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(5));
        _metrics.RecordWorkingSet("memory.working_set_solution_open");
    }

    public async Task OpenAsync(string path)
    {
        Welcome.Notification = null;
        _openTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
        var opened = await _host.OpenAsync(path, CancellationToken.None);
        if (opened.IsFailure)
        {
            _logger.LogWarning("Falha ao abrir {Path}: {Reason}", path, opened.Error.Message);
            Welcome.Notification = opened.Error.Message;
            return;
        }

        var target = _host.Target!;
        _openedPath = Path.GetFullPath(path);
        SolutionName = target.DisplayName;
        IsSolutionOpen = true;
        Problems.SetRoot(target.RootDirectory);
        Tests.SetTarget(target);
        _ = RunBar.LoadAsync(target);
        _ = Breakpoints.LoadAsync(target.SolutionPath ?? target.RootDirectory);
        _settingsPanel.RootDirectory = target.RootDirectory;
        Terminal.WorkingDirectory = target.RootDirectory;
        await Welcome.RecordOpenedAsync(Path.GetFullPath(path), target.DisplayName, CancellationToken.None);
        await Claude.OpenSolutionAsync(target.RootDirectory, target.DisplayName);
        if (Database is not null)
            await Database.FindInSolutionAsync(target.RootDirectory, CancellationToken.None);
        await Explorer.LoadAsync(target);
    }

    /// <summary>Abre um recente do menu: se já houver solução aberta, fecha antes (com confirmação).</summary>
    public async Task OpenRecentAsync(string path)
    {
        if (IsSolutionOpen)
        {
            await CloseSolutionAsync();
            if (IsSolutionOpen)
                return;
        }

        await OpenAsync(path);
    }

    public async Task OpenSolutionDialogAsync()
    {
        if (await _dialogs.PickSolutionAsync() is { } path)
            await OpenAsync(path);
    }

    public async Task OpenFolderDialogAsync()
    {
        if (await _dialogs.PickFolderAsync() is { } path)
            await OpenAsync(path);
    }

    /// <summary>
    /// Confirma arquivos não salvos, fecha as abas, encerra o servidor e volta à tela inicial com a
    /// solução no topo dos recentes. Cancelar a confirmação mantém tudo aberto.
    /// </summary>
    public async Task CloseSolutionAsync()
    {
        if (!await ConfirmConsolesAsync("fechar a solução") || !await Editor.ConfirmCloseAllAsync())
            return;

        ToolWindows.IsTerminalVisible = false;
        ToolWindows.IsTestsVisible = false;
        Tests.SetTarget(null);
        RunBar.Clear();
        _builds.Cancel();
        await RunPanel.CloseAllAsync();
        ToolWindows.IsRunVisible = false;
        await DebugPanel.CloseAsync();
        await Breakpoints.CloseAsync();
        ToolWindows.IsDebugVisible = false;
        await Terminal.CloseAllAsync();
        Terminal.WorkingDirectory = null;
        await Claude.CloseSolutionAsync();
        if (Database is not null)
        {
            await Database.CloseAllAsync(CancellationToken.None);
            await Database.FindInSolutionAsync(null, CancellationToken.None);
        }
        await _host.CloseAsync(CancellationToken.None);
        Explorer.Clear();
        Problems.SetRoot(null);
        _settingsPanel.RootDirectory = null;
        StatusBar.Status = ServerStatus.Stopped;
        _openTimestamp = null;

        if ((_openedPath, SolutionName) is ({ } path, { } name))
            await Welcome.RecordOpenedAsync(path, name, CancellationToken.None);

        _openedPath = null;
        SolutionName = null;
        IsSolutionOpen = false;
    }

    /// <summary>Antes de sair: confirma arquivos não salvos. Devolve <c>false</c> se o usuário cancelar.</summary>
    public async Task<bool> ConfirmExitAsync() => await ConfirmConsolesAsync("sair") && await Editor.ConfirmCloseAllAsync();

    private async Task ShutdownDatabaseAsync()
    {
        if (Database is null)
            return;

        await Database.CloseAllAsync(CancellationToken.None);
        if (Database.Client is IAsyncDisposable client)
            await client.DisposeAsync();
    }

    public async Task ShutdownAsync()
    {
        _builds.Cancel();
        await Task.WhenAll(Terminal.CloseAllAsync(), RunPanel.CloseAllAsync(), DebugPanel.CloseAsync(), Breakpoints.CloseAsync(), Claude.ShutdownAsync(), _host.DisposeAsync().AsTask(), Tests.ShutdownAsync(), ShutdownDatabaseAsync());
        await _metrics.DisposeAsync();
    }
}