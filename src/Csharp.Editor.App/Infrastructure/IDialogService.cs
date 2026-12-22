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

    /// <summary>Pede confirmação de uma ação (ex.: mandar para a Lixeira). Fechar a janela conta como cancelar.</summary>
    Task<bool> ConfirmAsync(string title, string message, string detail, string confirm);

    /// <summary>Mostra o painel de configurações (uma janela só; se já estiver aberta, traz para frente).</summary>
    void ShowSettings(Features.Settings.SettingsViewModel settings);

    /// <summary>Janela "Sobre": nome e versão.</summary>
    Task ShowAboutAsync();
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

    public async Task ShowAboutAsync()
    {
        if (Owner is not Window owner)
            return;

        var version = typeof(StorageDialogService).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), inherit: false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion.Split('+')[0] ?? "dev";

        var dialog = new Window
        {
            Title = "Sobre o Csharp.Editor",
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };

        var close = new Button { Content = "Fechar", IsDefault = true, IsCancel = true, MinWidth = 96, HorizontalAlignment = HorizontalAlignment.Right };
        close.Classes.Add("Primary");
        close.Click += (_, _) => dialog.Close();
        dialog.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(24),
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Csharp.Editor", FontSize = 18, FontWeight = Avalonia.Media.FontWeight.SemiBold },
                new TextBlock { Text = $"Versão {version}", Classes = { "Muted" } },
                new TextBlock { Text = $".NET {Environment.Version} · {System.Runtime.InteropServices.RuntimeInformation.OSDescription}", Classes = { "Muted" } },
                new TextBlock { Text = "Licenças de terceiros em THIRD-PARTY-NOTICES.md.", Classes = { "Muted" } },
                close,
            },
        };

        await dialog.ShowDialog(owner);
    }

    public async Task<bool> ConfirmAsync(string title, string message, string detail, string confirm)
    {
        if (Owner is not Window owner)
            return false;

        var dialog = new Window
        {
            Title = title,
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };

        var cancel = new Button { Content = "Cancelar", IsCancel = true, MinWidth = 96 };
        cancel.Click += (_, _) => dialog.Close(false);
        var accept = new Button { Content = confirm, IsDefault = true, MinWidth = 96 };
        accept.Classes.Add("Primary");
        accept.Click += (_, _) => dialog.Close(true);
        dialog.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = message, MaxWidth = 420, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new TextBlock { Text = detail, MaxWidth = 420, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Classes = { "Muted" } },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { cancel, accept },
                },
            },
        };

        return await dialog.ShowDialog<bool?>(owner) ?? false;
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