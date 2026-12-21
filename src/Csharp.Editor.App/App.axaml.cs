using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

using Csharp.Editor.App.Features.Shell;
using Csharp.Editor.App.Infrastructure;

using Microsoft.Extensions.DependencyInjection;

namespace Csharp.Editor.App;

internal sealed partial class App : Application
{
    private ServiceProvider? _services;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _services = new ServiceCollection().ConfigureAppLayer(new AppPaths()).BuildServiceProvider();
            // Antes da janela: a view do editor só se liga às ações rápidas e ao rename quando recebe o DataContext.
            _services.GetRequiredService<Features.Editor.EditorWorkspaceViewModel>().QuickActions =
                _services.GetRequiredService<Features.Editor.QuickActionsViewModel>();
            _services.GetRequiredService<Features.Editor.EditorWorkspaceViewModel>().Rename =
                _services.GetRequiredService<Features.Editor.RenameViewModel>();
            var window = _services.GetRequiredService<MainWindow>();
            _services.GetRequiredService<StorageDialogService>().Owner = window;
            _services.GetRequiredService<AvaloniaFocusedText>().Owner = window;
            _services.GetRequiredService<AvaloniaClipboardText>().Owner = window;
            _services.GetRequiredService<AvaloniaUrlLauncher>().Owner = window;
            _services.GetRequiredService<Csharp.Editor.Protocol.Lsp.Editing.WorkspaceEditFeature>().Handler =
                _services.GetRequiredService<Features.Editor.WorkspaceEditApplier>().ApplyAsync;
            var claude = _services.GetRequiredService<Features.Claude.ClaudePanelViewModel>();
            _services.GetRequiredService<Csharp.Editor.Protocol.Agent.Mcp.ApprovalTool>().Handler = claude.DecideAsync;
            claude.OpenBrowser = uri => _ = window.Launcher.LaunchUriAsync(uri);
            desktop.MainWindow = window;
            desktop.Exit += (_, _) => _services.Dispose();

            if (desktop.Args is [var path, ..])
                _services.GetRequiredService<MainWindowViewModel>().InitialPath = path;
        }

        base.OnFrameworkInitializationCompleted();
    }
}