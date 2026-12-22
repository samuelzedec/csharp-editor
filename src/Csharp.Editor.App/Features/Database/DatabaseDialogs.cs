using Avalonia.Controls;
using Avalonia.Layout;

using Csharp.Editor.Core.Data;

namespace Csharp.Editor.App.Features.Database;

/// <summary>Diálogos do banco a partir da janela principal.</summary>
internal sealed class DatabaseDialogs : IDatabaseDialogs
{
    public TopLevel? Owner { get; set; }

    public async Task<bool> EditConnectionAsync(ConnectionEditorViewModel editor)
    {
        if (Owner is not Window owner)
            return false;

        var dialog = new ConnectionDialog { DataContext = editor };
        return await dialog.ShowDialog<bool?>(owner) ?? false;
    }

    public async Task<PasswordAnswer?> AskPasswordAsync(ConnectionProfile profile, string? problem)
    {
        if (Owner is not Window owner)
            return null;

        var dialog = new Window
        {
            Title = $"Senha de {profile.Name}",
            Width = 400,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        var password = new TextBox { PasswordChar = '•', PlaceholderText = "senha" };
        var remember = new CheckBox { Content = "Lembrar no cofre do sistema", IsChecked = true };
        var cancel = new Button { Content = "Cancelar", IsCancel = true, MinWidth = 96 };
        cancel.Click += (_, _) => dialog.Close(null);
        var connect = new Button { Content = "Conectar", IsDefault = true, MinWidth = 96 };
        connect.Classes.Add("Primary");
        connect.Click += (_, _) =>
        {
            if (password.Text is { Length: > 0 } text)
                dialog.Close(new PasswordAnswer(text, remember.IsChecked == true));
        };

        var where = profile.Host.StartsWith('(') ? profile.Database : $"{profile.Host}/{profile.Database}";
        var content = new StackPanel { Margin = new Avalonia.Thickness(20), Spacing = 12 };
        content.Children.Add(new TextBlock { Text = $"{profile.Username} em {where}", TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        if (problem is not null)
        {
            var error = new TextBlock { Text = problem, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            error.Classes.Add("DbStatusError");
            content.Children.Add(error);
        }

        content.Children.Add(password);
        content.Children.Add(remember);
        content.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { cancel, connect },
        });
        dialog.Content = content;
        dialog.Opened += (_, _) => password.Focus();
        return await dialog.ShowDialog<PasswordAnswer?>(owner);
    }
}