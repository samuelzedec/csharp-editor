using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Explorer;
using Csharp.Editor.App.Features.Problems;
using Csharp.Editor.App.Features.StatusBar;
using Csharp.Editor.App.Features.Terminal;
using Csharp.Editor.App.Features.Welcome;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.Protocol.Roslyn;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.App.Features.Shell;

internal sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly ILanguageServerHost _host;
    private readonly IUiDispatcher _ui;
    private readonly IDialogService _dialogs;
    private readonly ILogger<MainWindowViewModel> _logger;
    private readonly CommandRegistry _commands;
    private readonly KeymapProvider _keymaps;
    private readonly ExternalTerminal _terminal;

    public MainWindowViewModel(
        ILanguageServerHost host,
        IUiDispatcher ui,
        IDialogService dialogs,
        CommandRegistry commands,
        KeymapProvider keymaps,
        ExternalTerminal terminal,
        WelcomeViewModel welcome,
        ExplorerViewModel explorer,
        ProblemsViewModel problems,
        StatusBarViewModel statusBar,
        ILogger<MainWindowViewModel> logger)
    {
        (_host, _ui, _dialogs, _logger) = (host, ui, dialogs, logger);
        (_commands, _keymaps, _terminal) = (commands, keymaps, terminal);
        (Welcome, Explorer, Problems, StatusBar) = (welcome, explorer, problems, statusBar);

        _host.StatusChanged += status => _ui.Post(() => StatusBar.Status = status);
        _host.ProgressChanged += progress => _ui.Post(() => StatusBar.ApplyProgress(progress));
        Problems.SummaryChanged += StatusBar.ApplyDiagnostics;

        RegisterCommands();
        Welcome.OpenSolution = _commands.Command(CommandIds.SolutionOpen);
        Welcome.OpenFolder = _commands.Command(CommandIds.SolutionOpenFolder);
        Welcome.OpenTerminal = _commands.Command(CommandIds.TerminalOpenExternal);
        Welcome.OpenRecent = _commands.Command(CommandIds.WelcomeOpenSelected);
        Welcome.RemoveRecent = _commands.Command(CommandIds.WelcomeRemoveRecent);
        Explorer.OpenInTerminal = _commands.Command(CommandIds.TerminalOpenExternal);
    }

    public WelcomeViewModel Welcome { get; }
    public ExplorerViewModel Explorer { get; }
    public ProblemsViewModel Problems { get; }
    public StatusBarViewModel StatusBar { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial string? SolutionName { get; private set; }

    [ObservableProperty]
    public partial bool IsSolutionOpen { get; private set; }

    partial void OnIsSolutionOpenChanged(bool value) => _commands.RefreshAvailability();

    /// <summary>Solução passada na linha de comando; sem ela a IDE fica na tela inicial.</summary>
    public string? InitialPath { get; set; }

    /// <summary>Carrega keymap e recentes e abre <see cref="InitialPath"/>; chamado quando a janela abre.</summary>
    public async Task InitializeAsync()
    {
        await _keymaps.LoadAsync(CancellationToken.None);
        await Welcome.LoadAsync(CancellationToken.None);
        if (InitialPath is { } path)
            await OpenAsync(path);
    }

    private void RegisterCommands()
    {
        _commands.Register(CommandIds.SolutionOpen, "Abrir solução…", _ => OpenSolutionDialogAsync());
        _commands.Register(CommandIds.SolutionOpenFolder, "Abrir pasta…", _ => OpenFolderDialogAsync());
        _commands.Register(CommandIds.SolutionClose, "Fechar solução", _ => CloseSolutionAsync(), _ => IsSolutionOpen);
        _commands.Register(CommandIds.TerminalOpenExternal, "Abrir no terminal", parameter => OpenTerminalAsync(parameter as string));
        _commands.Register(CommandIds.ExplorerToggleView, "Alternar modo do explorer", _ => Explorer.ToggleViewAsync(), _ => IsSolutionOpen);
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

    public string Title => SolutionName is null ? "Csharp.Editor" : $"{SolutionName} — Csharp.Editor";

    public async Task OpenAsync(string path)
    {
        Welcome.Notification = null;
        var opened = await _host.OpenAsync(path, CancellationToken.None);
        if (opened.IsFailure)
        {
            _logger.LogWarning("Falha ao abrir {Path}: {Reason}", path, opened.Error.Message);
            Welcome.Notification = opened.Error.Message;
            return;
        }

        var target = _host.Target!;
        SolutionName = target.DisplayName;
        IsSolutionOpen = true;
        Problems.SetRoot(target.RootDirectory);
        await Welcome.RecordOpenedAsync(Path.GetFullPath(path), target.DisplayName, CancellationToken.None);
        await Explorer.LoadAsync(target);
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

    public async Task CloseSolutionAsync()
    {
        await _host.CloseAsync(CancellationToken.None);
        Explorer.Clear();
        Problems.SetRoot(null);
        SolutionName = null;
        IsSolutionOpen = false;
        StatusBar.Status = ServerStatus.Stopped;
    }

    public async Task ShutdownAsync() => await _host.DisposeAsync();
}