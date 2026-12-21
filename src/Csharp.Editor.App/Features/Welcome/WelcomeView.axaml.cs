using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Csharp.Editor.App.Features.Welcome;

internal sealed partial class WelcomeView : UserControl
{
    public WelcomeView()
    {
        InitializeComponent();
        RecentList.Tapped += OnRecentTapped;
    }

    /// <summary>Clique num recente abre a solução (pelo comando); cliques nos botões da linha não contam.</summary>
    private void OnRecentTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is not Visual source || source.FindAncestorOfType<Button>(includeSelf: true) is not null)
            return;

        if (DataContext is WelcomeViewModel { OpenRecent: { } open } && source.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is RecentItemViewModel item && open.CanExecute(item))
            open.Execute(item);
    }
}