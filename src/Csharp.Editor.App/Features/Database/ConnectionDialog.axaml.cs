using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Csharp.Editor.App.Features.Database;

internal sealed partial class ConnectionDialog : Window
{
    private CancellationTokenSource? _test;

    public ConnectionDialog()
    {
        InitializeComponent();
        Opened += (_, _) => ConnectionStringBox.Focus();
        Closed += (_, _) => _test?.Cancel();
    }

    private ConnectionEditorViewModel? Editor => DataContext as ConnectionEditorViewModel;

    private async void OnTest(object? sender, RoutedEventArgs e)
    {
        if (Editor is not { } editor)
            return;

        _test?.Cancel();
        _test = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await editor.TestAsync(_test.Token);
        }
        catch (OperationCanceledException)
        {
            editor.ShowStatus("O teste demorou demais e foi cancelado.", error: true);
        }
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        if (Editor is not { } editor)
            return;

        var built = editor.Build();
        if (built.IsFailure)
        {
            editor.ShowStatus(built.Error.Message, error: true);
            return;
        }

        Close(true);
    }
}