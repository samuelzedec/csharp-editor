using Avalonia.Controls;
using Avalonia.Input;

namespace Csharp.Editor.App.Features.Explorer;

internal sealed partial class ExplorerView : UserControl
{
    public ExplorerView()
    {
        InitializeComponent();
        Tree.DoubleTapped += OnDoubleTapped;
    }

    private async void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is ExplorerViewModel viewModel && e.Source is Control { DataContext: FileTreeNode node })
            await viewModel.ActivateAsync(node);
    }
}
