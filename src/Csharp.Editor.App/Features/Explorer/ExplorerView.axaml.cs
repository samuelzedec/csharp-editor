using Avalonia.Controls;
using Avalonia.Input;

namespace Csharp.Editor.App.Features.Explorer;

internal sealed partial class ExplorerView : UserControl
{
    public ExplorerView()
    {
        InitializeComponent();
        Tree.Tapped += OnTapped;
        Tree.DoubleTapped += OnDoubleTapped;
    }

    private async void OnTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is ExplorerViewModel viewModel && e.Source is Control { DataContext: FileTreeNode node })
            await viewModel.OnClickedAsync(node);
    }

    private async void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is ExplorerViewModel viewModel && e.Source is Control { DataContext: FileTreeNode node })
            await viewModel.OnDoubleClickedAsync(node);
    }
}