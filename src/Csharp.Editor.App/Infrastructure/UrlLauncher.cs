using Avalonia.Controls;

namespace Csharp.Editor.App.Infrastructure;

/// <summary>Abre uma URL no navegador padrão do sistema.</summary>
internal interface IUrlLauncher
{
    Task OpenAsync(Uri uri);
}

internal sealed class AvaloniaUrlLauncher : IUrlLauncher
{
    public TopLevel? Owner { get; set; }

    public async Task OpenAsync(Uri uri)
    {
        if (Owner?.Launcher is { } launcher)
            await launcher.LaunchUriAsync(uri);
    }
}