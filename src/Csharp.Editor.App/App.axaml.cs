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
            var window = _services.GetRequiredService<MainWindow>();
            _services.GetRequiredService<StorageDialogService>().Owner = window;
            desktop.MainWindow = window;
            desktop.Exit += (_, _) => _services.Dispose();

            if (desktop.Args is [var path, ..])
                window.Opened += async (_, _) => await _services.GetRequiredService<MainWindowViewModel>().OpenAsync(path);
        }

        base.OnFrameworkInitializationCompleted();
    }
}