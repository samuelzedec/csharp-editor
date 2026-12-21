using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Csharp.Editor.App.Features.Explorer;
using Csharp.Editor.App.Features.Problems;
using Csharp.Editor.App.Features.StatusBar;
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

    public MainWindowViewModel(
        ILanguageServerHost host,
        IUiDispatcher ui,
        IDialogService dialogs,
        ExplorerViewModel explorer,
        ProblemsViewModel problems,
        StatusBarViewModel statusBar,
        ILogger<MainWindowViewModel> logger)
    {
        (_host, _ui, _dialogs, _logger) = (host, ui, dialogs, logger);
        (Explorer, Problems, StatusBar) = (explorer, problems, statusBar);

        _host.StatusChanged += status => _ui.Post(() => StatusBar.Status = status);
        _host.ProgressChanged += progress => _ui.Post(() => StatusBar.ApplyProgress(progress));
        Problems.SummaryChanged += StatusBar.ApplyDiagnostics;
    }

    public ExplorerViewModel Explorer { get; }
    public ProblemsViewModel Problems { get; }
    public StatusBarViewModel StatusBar { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial string? SolutionName { get; private set; }

    [ObservableProperty]
    public partial bool IsSolutionOpen { get; private set; }

    [ObservableProperty]
    public partial string? Notification { get; set; }

    public string Title => SolutionName is null ? "Csharp.Editor" : $"{SolutionName} — Csharp.Editor";

    public async Task OpenAsync(string path)
    {
        Notification = null;
        var opened = await _host.OpenAsync(path, CancellationToken.None);
        if (opened.IsFailure)
        {
            _logger.LogWarning("Falha ao abrir {Path}: {Reason}", path, opened.Error.Message);
            Notification = opened.Error.Message;
            return;
        }

        var target = _host.Target!;
        SolutionName = target.DisplayName;
        IsSolutionOpen = true;
        Problems.SetRoot(target.RootDirectory);
        await Explorer.LoadRootAsync(target.RootDirectory);
    }

    [RelayCommand]
    public async Task OpenSolutionDialogAsync()
    {
        if (await _dialogs.PickSolutionAsync() is { } path)
            await OpenAsync(path);
    }

    [RelayCommand]
    public async Task OpenFolderDialogAsync()
    {
        if (await _dialogs.PickFolderAsync() is { } path)
            await OpenAsync(path);
    }

    [RelayCommand]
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