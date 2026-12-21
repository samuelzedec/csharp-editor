using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Csharp.Editor.App.Infrastructure;

internal interface IDialogService
{
    Task<string?> PickSolutionAsync();

    Task<string?> PickFolderAsync();
}

/// <summary>Diálogos nativos de abrir, a partir da janela principal.</summary>
internal sealed class StorageDialogService : IDialogService
{
    private static readonly FilePickerFileType Solutions = new("Soluções .NET") { Patterns = ["*.sln", "*.slnx"] };

    public TopLevel? Owner { get; set; }

    public async Task<string?> PickSolutionAsync()
    {
        if (Owner?.StorageProvider is not { CanOpen: true } storage)
            return null;

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Abrir solução",
            AllowMultiple = false,
            FileTypeFilter = [Solutions],
        });

        return files is [var file, ..] ? file.TryGetLocalPath() : null;
    }

    public async Task<string?> PickFolderAsync()
    {
        if (Owner?.StorageProvider is not { CanPickFolder: true } storage)
            return null;

        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Abrir pasta", AllowMultiple = false });
        return folders is [var folder, ..] ? folder.TryGetLocalPath() : null;
    }
}
