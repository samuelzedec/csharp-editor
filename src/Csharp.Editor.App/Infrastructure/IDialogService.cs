using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace Csharp.Editor.App.Infrastructure;

internal enum SaveChoice
{
    Save,
    Discard,
    Cancel,
}

internal interface IDialogService
{
    Task<string?> PickSolutionAsync();

    Task<string?> PickFolderAsync();

    /// <summary>Pergunta se salva as alterações antes de fechar: Salvar, Não salvar ou Cancelar.</summary>
    Task<SaveChoice> AskSaveChangesAsync(string message);

    /// <summary>Mostra o painel de configurações (uma janela só; se já estiver aberta, traz para frente).</summary>
    void ShowSettings(Features.Settings.SettingsViewModel settings);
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

    private Features.Settings.SettingsWindow? _settingsWindow;

    public void ShowSettings(Features.Settings.SettingsViewModel settings)
    {
        if (_settingsWindow is { } open)
        {
            open.Activate();
            return;
        }

        var window = new Features.Settings.SettingsWindow { DataContext = settings };
        window.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow = window;
        if (Owner is Window owner)
            window.Show(owner);
        else
            window.Show();
    }

    public async Task<SaveChoice> AskSaveChangesAsync(string message)
    {
        if (Owner is not Window owner)
            return SaveChoice.Cancel;

        var dialog = new Window
        {
            Title = "Alterações não salvas",
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };

        Button Choice(string text, SaveChoice choice, bool isDefault = false, bool isCancel = false)
        {
            var button = new Button { Content = text, IsDefault = isDefault, IsCancel = isCancel, MinWidth = 96 };
            if (isDefault)
                button.Classes.Add("Primary");
            button.Click += (_, _) => dialog.Close(choice);
            return button;
        }

        dialog.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = message, MaxWidth = 420, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new TextBlock { Text = "As alterações serão perdidas se você não salvar.", Classes = { "Muted" } },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children =
                    {
                        Choice("Não salvar", SaveChoice.Discard),
                        Choice("Cancelar", SaveChoice.Cancel, isCancel: true),
                        Choice("Salvar", SaveChoice.Save, isDefault: true),
                    },
                },
            },
        };

        return await dialog.ShowDialog<SaveChoice?>(owner) ?? SaveChoice.Cancel;
    }
}