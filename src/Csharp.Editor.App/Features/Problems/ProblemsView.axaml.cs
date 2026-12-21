using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Csharp.Editor.App.Features.Problems;

internal sealed partial class ProblemsView : UserControl
{
    public ProblemsView()
    {
        InitializeComponent();
        List.Tapped += OnTapped;
    }

    private void OnTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is ProblemsViewModel viewModel && e.Source is Control { DataContext: ProblemItem item } source && source.FindAncestorOfType<Button>(includeSelf: true) is null)
            viewModel.Navigate(item);
    }
}