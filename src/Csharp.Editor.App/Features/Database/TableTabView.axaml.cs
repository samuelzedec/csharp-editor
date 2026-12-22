using System.ComponentModel;

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

using AvaloniaEdit.TextMate;

using Csharp.Editor.App.Features.Editor;

namespace Csharp.Editor.App.Features.Database;

/// <summary>Aba de tabela: liga a grade ao view model e mostra o DDL num editor só leitura com realce SQL.</summary>
internal sealed partial class TableTabView : UserControl
{
    private static readonly EditorTheme CodeTheme = new();
    private TableTabViewModel? _viewModel;

    public TableTabView()
    {
        InitializeComponent();
        var textMate = DdlEditor.InstallTextMate(CodeTheme);
        textMate.SetGrammar(CodeTheme.ScopeForFile("ddl.sql"));
        DdlEditor.Background = CodeTheme.Brush("editor.background") ?? DdlEditor.Background;
        DdlEditor.Foreground = CodeTheme.Brush("editor.foreground") ?? DdlEditor.Foreground;
        DdlEditor.LineNumbersForeground = CodeTheme.Brush("editorLineNumber.foreground") ?? DdlEditor.LineNumbersForeground;
        DdlEditor.TextArea.SelectionBrush = CodeTheme.Brush("editor.selectionBackground") ?? DdlEditor.TextArea.SelectionBrush;
        DataGrid.HeaderClicked += async (_, e) => await (_viewModel?.SortAsync(e.Column) ?? Task.CompletedTask);
        DataGrid.CellSelected += async (_, e) => await (_viewModel?.SelectCellAsync(e.Row, e.Column) ?? Task.CompletedTask);
        DataGrid.CellActivated += async (_, e) =>
        {
            if (_viewModel is not null && e.Modifier)
                await _viewModel.FollowAsync(e.Row, e.Column);
        };
        DetailGrid.CellActivated += async (_, e) =>
        {
            if (_viewModel is { IsRelationsSection: true })
                await _viewModel.OpenRelationAsync(e.Row);
        };
    }

    /// <summary>Grade com foco nesta aba (dados ou detalhe), para os comandos de copiar e seguir.</summary>
    internal ResultGrid? FocusedGrid => DataGrid.IsFocused ? DataGrid : DetailGrid.IsFocused ? DetailGrid : null;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
            _viewModel.FilterRequested -= OnFilterRequested;
        }

        _viewModel = DataContext as TableTabViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelChanged;
            _viewModel.FilterRequested += OnFilterRequested;
        }

        DdlEditor.Text = _viewModel?.Ddl ?? string.Empty;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TableTabViewModel.Ddl))
            DdlEditor.Text = _viewModel?.Ddl ?? string.Empty;
    }

    private void OnFilterRequested() =>
        Dispatcher.UIThread.Post(() => FilterValueBox.Focus(), DispatcherPriority.Loaded);

    private async void OnRemoveFilter(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not null && sender is Control { DataContext: FilterChip chip })
            await _viewModel.RemoveFilterAsync(chip);
    }

    private void OnCloseValue(object? sender, RoutedEventArgs e) => _viewModel?.CloseValue();
}