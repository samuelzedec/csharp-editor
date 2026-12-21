using System.ComponentModel;

using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Csharp.Editor.App.Features.Terminal;

internal sealed partial class TerminalPanelView : UserControl
{
    private TerminalPanelViewModel? _panel;

    public TerminalPanelView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_panel is not null)
            _panel.Tabs.CollectionChanged -= OnTabsChanged;

        _panel = DataContext as TerminalPanelViewModel;
        if (_panel is null)
            return;

        _panel.Tabs.CollectionChanged += OnTabsChanged;
        foreach (var tab in _panel.Tabs)
            tab.PropertyChanged += OnTabChanged;
    }

    private void OnTabsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        foreach (var tab in e.NewItems?.OfType<TerminalTabViewModel>() ?? [])
            tab.PropertyChanged += OnTabChanged;

        foreach (var tab in e.OldItems?.OfType<TerminalTabViewModel>() ?? [])
            tab.PropertyChanged -= OnTabChanged;
    }

    /// <summary>Renomear: o campo aparece no lugar do título, focado e com o texto selecionado.</summary>
    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(TerminalTabViewModel.IsRenaming) || sender is not TerminalTabViewModel { IsRenaming: true } tab)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            var box = TabStrip.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(candidate => ReferenceEquals(candidate.DataContext, tab));
            if (box is null)
                return;

            box.Focus();
            box.SelectAll();
        }, DispatcherPriority.Input);
    }
}