using Avalonia.Controls;
using Avalonia.Input;

namespace Csharp.Editor.App.Features.Tests;

internal sealed partial class TestsPanelView : UserControl
{
    public TestsPanelView()
    {
        InitializeComponent();
        Tree.SelectionChanged += OnSelectionChanged;
        Tree.Tapped += OnTapped;
        Tree.DoubleTapped += OnDoubleTapped;
    }

    private TestsPanelViewModel? ViewModel => DataContext as TestsPanelViewModel;

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e) =>
        ViewModel?.SetSelection([.. Tree.SelectedItems?.OfType<TestRow>() ?? []]);

    /// <summary>Clicar na seta recolhe ou expande o nó.</summary>
    private void OnTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is TextBlock { Name: "Glyph", DataContext: TestRow row })
            ViewModel?.Toggle(row);
    }

    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Control { DataContext: TestRow { HasChildren: true } row } source && source is not TextBlock { Name: "Glyph" })
            ViewModel?.Toggle(row);
    }
}