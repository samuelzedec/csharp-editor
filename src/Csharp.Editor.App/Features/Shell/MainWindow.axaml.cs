using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

using Csharp.Editor.App.Features.Commands;

namespace Csharp.Editor.App.Features.Shell;

internal sealed partial class MainWindow : Window
{
    private bool _shutdownCompleted;

    public MainWindow()
    {
        InitializeComponent();
        TitleBar.PointerPressed += OnTitleBarPointerPressed;
        if (OperatingSystem.IsMacOS())
            TitleBar.Padding = new Thickness(78, 0, 12, 0);
    }

    public MainWindow(MainWindowViewModel viewModel, KeyboardRouter keyboard, Infrastructure.Metrics.MetricsLog metrics) : this()
    {
        DataContext = viewModel;
        keyboard.Attach(this);
        Opened += async (_, _) =>
        {
            RequestAnimationFrame(_ => metrics.RecordElapsed("startup.window_visible", Infrastructure.Metrics.MetricsLog.ProcessStart));
            await viewModel.InitializeAsync();
        };
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    /// <summary>
    /// Fecha o servidor de linguagem de forma assíncrona antes de deixar a janela fechar, sem bloquear a
    /// UI thread: o primeiro fechamento é cancelado e refeito quando o desligamento termina.
    /// </summary>
    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_shutdownCompleted || DataContext is not MainWindowViewModel viewModel)
            return;

        e.Cancel = true;
        if (!await viewModel.ConfirmExitAsync())
            return;

        await viewModel.ShutdownAsync();
        _shutdownCompleted = true;
        Close();
    }
}