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

    /// <summary>Escolhe de onde importar um keymap: uma IDE encontrada ou um arquivo. Nulo se cancelado.</summary>
    Task<string?> PickKeymapSourceAsync(IReadOnlyList<Features.Commands.Import.KeymapSource> found);

    /// <summary>Mostra o relatório da importação; devolve o que aplicar (com ou sem Ctrl → Cmd) ou nulo se cancelado.</summary>
    Task<Features.Commands.Import.KeymapImportReport?> ConfirmKeymapImportAsync(Features.Commands.Import.KeymapImportPreview preview);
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

    private static readonly FilePickerFileType Keymaps = new("Keymaps") { Patterns = ["*.json", "*.xml", "*.zip", "*.vssettings"] };

    public async Task<string?> PickKeymapSourceAsync(IReadOnlyList<Features.Commands.Import.KeymapSource> found)
    {
        if (Owner is not Window owner)
            return null;

        var dialog = new Window
        {
            Title = "Importar keymap",
            Width = 520,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };

        var list = new ListBox { ItemsSource = found, MaxHeight = 220, IsVisible = found.Count > 0 };
        var import = new Button { Content = "Importar", IsDefault = true, MinWidth = 96, IsEnabled = false };
        import.Classes.Add("Primary");
        list.SelectionChanged += (_, _) => import.IsEnabled = list.SelectedItem is not null;
        import.Click += (_, _) => dialog.Close((list.SelectedItem as Features.Commands.Import.KeymapSource)?.Path);
        var cancel = new Button { Content = "Cancelar", IsCancel = true, MinWidth = 96 };
        cancel.Click += (_, _) => dialog.Close(null);
        var file = new Button { Content = "Escolher arquivo…", MinWidth = 96 };
        file.Click += async (_, _) =>
        {
            var files = await dialog.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Keymap de outra IDE",
                AllowMultiple = false,
                FileTypeFilter = [Keymaps],
            });
            if (files is [var picked, ..] && picked.TryGetLocalPath() is { } path)
                dialog.Close(path);
        };

        dialog.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(20),
            Spacing = 12,
            Children =
            {
                new TextBlock
                {
                    Text = found.Count > 0 ? "IDEs encontradas nesta máquina:" : "Nenhum keymap do VS Code ou do Rider foi encontrado nesta máquina.",
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                },
                list,
                new TextBlock
                {
                    Text = "Aceita keybindings.json do VS Code, keymap .xml ou .zip do Export Settings do Rider/IntelliJ e .vssettings do Visual Studio. Nada é alterado na outra IDE.",
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                    Classes = { "Muted" },
                },
                new DockPanel
                {
                    LastChildFill = false,
                    Children =
                    {
                        file,
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Spacing = 8,
                            [DockPanel.DockProperty] = Dock.Right,
                            Children = { cancel, import },
                        },
                    },
                },
            },
        };

        return await dialog.ShowDialog<string?>(owner);
    }

    public async Task<Features.Commands.Import.KeymapImportReport?> ConfirmKeymapImportAsync(Features.Commands.Import.KeymapImportPreview preview)
    {
        if (Owner is not Window owner)
            return null;

        var dialog = new Window
        {
            Title = "Importar keymap",
            Width = 600,
            Height = 560,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };

        var sections = new StackPanel { Spacing = 4 };
        var convert = new CheckBox
        {
            Content = "Converter Ctrl em Cmd (o keymap é de Windows/Linux)",
            IsChecked = preview.Converted is not null,
            IsVisible = preview.Converted is not null,
        };
        var title = new TextBlock { FontWeight = Avalonia.Media.FontWeight.SemiBold, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        Features.Commands.Import.KeymapImportReport Current() => convert.IsChecked == true && preview.Converted is { } converted ? converted : preview.Original;

        void Render()
        {
            var report = Current();
            title.Text = $"{report.Source} → preset {report.Preset}";
            sections.Children.Clear();
            void Section(string name, IReadOnlyList<string> items)
            {
                if (items.Count == 0)
                    return;

                sections.Children.Add(new TextBlock { Text = $"{name} ({items.Count})", FontWeight = Avalonia.Media.FontWeight.SemiBold, Margin = new Avalonia.Thickness(0, 8, 0, 0) });
                foreach (var item in items)
                    sections.Children.Add(new SelectableTextBlock { Text = item, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
            }

            Section("Conflitos", report.Conflicts);
            Section("Mapeados", report.Mapped);
            Section("Não mapeados", report.Unmapped);
            Section("Ignorados", report.Ignored);
            Section("Reservados pelo sistema", report.Reserved);
        }

        convert.IsCheckedChanged += (_, _) => Render();
        Render();

        var cancel = new Button { Content = "Cancelar", IsCancel = true, MinWidth = 96 };
        cancel.Click += (_, _) => dialog.Close(null);
        var apply = new Button { Content = "Aplicar", IsDefault = true, MinWidth = 96 };
        apply.Classes.Add("Primary");
        apply.Click += (_, _) => dialog.Close(Current());

        var footer = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                new TextBlock
                {
                    Text = "Aplicar substitui o seu keymap.json; a versão atual fica em keymap.json.bak. Cancelar não muda nada.",
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                    Classes = { "Muted" },
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { cancel, apply },
                },
            },
        };
        var header = new StackPanel { Spacing = 8, Children = { title, convert } };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        dialog.Content = new DockPanel
        {
            Margin = new Avalonia.Thickness(20),
            Children = { header, footer, new ScrollViewer { Content = sections, Margin = new Avalonia.Thickness(0, 8) } },
        };

        return await dialog.ShowDialog<Features.Commands.Import.KeymapImportReport?>(owner);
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