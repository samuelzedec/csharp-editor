using System.Collections.Specialized;

using Avalonia.Controls;

namespace Csharp.Editor.App.Features.Terminal;

/// <summary>Os terminais de uma aba: um sozinho ou dois lado a lado com divisor arrastável.</summary>
internal sealed class TerminalTabView : Grid
{
    private TerminalTabViewModel? _tab;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_tab is not null)
            _tab.Panes.CollectionChanged -= OnPanesChanged;

        _tab = DataContext as TerminalTabViewModel;
        if (_tab is not null)
            _tab.Panes.CollectionChanged += OnPanesChanged;

        Rebuild();
    }

    private void OnPanesChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    private void Rebuild()
    {
        Children.Clear();
        ColumnDefinitions.Clear();
        if (_tab is null)
            return;

        for (var i = 0; i < _tab.Panes.Count; i++)
        {
            if (i > 0)
            {
                ColumnDefinitions.Add(new ColumnDefinition(4, GridUnitType.Pixel));
                var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Columns };
                splitter.Classes.Add("Splitter");
                SetColumn(splitter, ColumnDefinitions.Count - 1);
                Children.Add(splitter);
            }

            ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            var view = new TerminalInstanceView { DataContext = _tab.Panes[i] };
            SetColumn(view, ColumnDefinitions.Count - 1);
            Children.Add(view);
        }
    }
}