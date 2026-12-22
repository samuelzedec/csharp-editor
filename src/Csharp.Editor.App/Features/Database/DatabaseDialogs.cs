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

    public async Task<TransactionChoice> AskPendingTransactionAsync(string connectionName, string action)
    {
        if (Owner is not Window owner)
            return TransactionChoice.Cancel;

        var dialog = Dialog($"Transação aberta em {connectionName}", 440);
        var content = new StackPanel { Margin = new Avalonia.Thickness(20), Spacing = 12 };
        content.Children.Add(new TextBlock
        {
            Text = $"Há alterações não confirmadas em {connectionName}. Confirme ou desfaça antes de {action}.",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        });
        content.Children.Add(Buttons(
            Choice(dialog, "Cancelar", TransactionChoice.Cancel, isCancel: true),
            Choice(dialog, "Desfazer", TransactionChoice.Rollback),
            Choice(dialog, "Confirmar", TransactionChoice.Commit, primary: true)));
        dialog.Content = content;
        return await dialog.ShowDialog<TransactionChoice?>(owner) ?? TransactionChoice.Cancel;
    }

    public async Task<bool> ConfirmWriteAsync(string connectionName, string sql)
    {
        if (Owner is not Window owner)
            return false;

        var dialog = Dialog($"Escrever em {connectionName}?", 520);
        var content = new StackPanel { Margin = new Avalonia.Thickness(20), Spacing = 12 };
        content.Children.Add(new TextBlock
        {
            Text = $"{connectionName} pede confirmação antes de alterar o banco. A instrução abaixo pode mudar dados ou estrutura.",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        });
        var statement = new SelectableTextBlock { Text = sql.Length > 2000 ? sql[..2000] + "…" : sql, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        statement.Classes.Add("CellValue");
        content.Children.Add(new Border { MaxHeight = 220, Child = new ScrollViewer { Content = statement } });
        content.Children.Add(Buttons(
            Choice(dialog, "Cancelar", false, isCancel: true),
            Choice(dialog, "Executar", true, primary: true)));
        dialog.Content = content;
        return await dialog.ShowDialog<bool?>(owner) == true;
    }

    public async Task<ConnectionProfile?> ChooseConnectionAsync(IReadOnlyList<ConnectionProfile> profiles, string action)
    {
        if (Owner is not Window owner)
            return null;

        var dialog = Dialog($"Em qual conexão {action}?", 420);
        var content = new StackPanel { Margin = new Avalonia.Thickness(20), Spacing = 8 };
        content.Children.Add(new TextBlock { Text = "O SQL do código vale para mais de uma conexão. Escolha uma:", TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        foreach (var profile in profiles)
        {
            var choice = Choice(dialog, $"{profile.Name} ({(profile.Kind == DatabaseKind.Oracle ? "Oracle" : "PostgreSQL")})", profile);
            choice.HorizontalAlignment = HorizontalAlignment.Stretch;
            choice.HorizontalContentAlignment = HorizontalAlignment.Left;
            content.Children.Add(choice);
        }

        content.Children.Add(Buttons(Choice<ConnectionProfile?>(dialog, "Cancelar", null, isCancel: true)));
        dialog.Content = content;
        return await dialog.ShowDialog<ConnectionProfile?>(owner);
    }

    private static Window Dialog(string title, double width) => new()
    {
        Title = title,
        Width = width,
        SizeToContent = SizeToContent.Height,
        CanResize = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        ShowInTaskbar = false,
    };

    private static Button Choice<T>(Window dialog, string text, T value, bool primary = false, bool isCancel = false)
    {
        var button = new Button { Content = text, MinWidth = 96, IsCancel = isCancel, IsDefault = primary };
        if (primary)
            button.Classes.Add("Primary");

        button.Click += (_, _) => dialog.Close(value);
        return button;
    }

    private static StackPanel Buttons(params Button[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        panel.Children.AddRange(buttons);
        return panel;
    }
}