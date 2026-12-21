using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

using Csharp.Editor.App.Features.Commands;

namespace Csharp.Editor.App.Features.Shell;

internal sealed partial class MainWindow : Window
{
    private bool _shutdownCompleted;
    private NativeMenu? _appMenu;
    private NativeMenu? _windowMenu;

    public MainWindow()
    {
        InitializeComponent();
        TitleBar.PointerPressed += OnTitleBarPointerPressed;
        if (OperatingSystem.IsMacOS())
            TitleBar.Padding = new Thickness(78, 0, 12, 0);
    }

    public MainWindow(MainWindowViewModel viewModel, KeyboardRouter keyboard, Infrastructure.Metrics.MetricsLog metrics, Features.Menu.MenuBuilder menus) : this()
    {
        DataContext = viewModel;
        keyboard.Attach(this);
        viewModel.QuitRequested += Close;
        viewModel.Welcome.RecentsChanged += () => BuildMenus(menus);
        Opened += async (_, _) =>
        {
            RequestAnimationFrame(_ => metrics.RecordElapsed("startup.window_visible", Infrastructure.Metrics.MetricsLog.ProcessStart));
            await viewModel.InitializeAsync();
            BuildMenus(menus);
        };
    }

    /// <summary>
    /// Barra de menus a partir do registro de comandos: nativa no topo da tela no macOS (com o menu do
    /// aplicativo), na barra de título nos demais. Refeita quando keymap ou recentes mudam.
    /// </summary>
    private void BuildMenus(Features.Menu.MenuBuilder menus)
    {
        var groups = Features.Menu.MainMenu.Build(OperatingSystem.IsMacOS());
        if (OperatingSystem.IsMacOS())
        {
            var appGroup = groups.First(group => group.Title == "App");
            if (_appMenu is null && Application.Current is { } application)
            {
                _appMenu = new NativeMenu();
                NativeMenu.SetMenu(application, _appMenu);
            }

            if (_windowMenu is null)
            {
                _windowMenu = new NativeMenu();
                NativeMenu.SetMenu(this, _windowMenu);
            }

            Refill(_appMenu, menus.BuildNative(appGroup.Items));
            Refill(_windowMenu, menus.BuildNative([.. groups.Where(group => group != appGroup)]));
            return;
        }

        MenuBar.Items.Clear();
        foreach (var item in menus.BuildMenuItems(groups))
            MenuBar.Items.Add(item);

        MenuBar.IsVisible = true;
    }

    /// <summary>O exportador nativo do macOS exige a mesma instância de menu: só os itens são trocados.</summary>
    private static void Refill(NativeMenu? menu, IReadOnlyList<NativeMenuItemBase> items)
    {
        if (menu is null)
            return;

        menu.Items.Clear();
        foreach (var item in items)
            menu.Items.Add(item);
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual source && source.FindAncestorOfType<Avalonia.Controls.Menu>(includeSelf: true) is not null)
            return;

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