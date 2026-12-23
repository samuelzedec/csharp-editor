using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace Csharp.Editor.App.Features.Search;

/// <summary>
/// Janela flutuante sobre o workbench. Só cuida de foco e mouse: as teclas (setas, Enter, Esc, Tab)
/// vêm do keymap pelo contexto <c>quickPick</c> (ADR-0009). Perder o foco fecha.
/// </summary>
internal sealed partial class QuickPickView : UserControl
{
    private QuickPickViewModel? _viewModel;

    public QuickPickView()
    {
        InitializeComponent();
        Results.Tapped += (_, _) => _ = _viewModel?.AcceptAsync();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsKeyboardFocusWithinProperty || IsKeyboardFocusWithin || _viewModel is not { IsOpen: true } viewModel)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            if (!IsKeyboardFocusWithin)
                viewModel.Close();
        });
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
            _viewModel.PropertyChanged -= OnViewModelChanged;

        _viewModel = DataContext as QuickPickViewModel;
        if (_viewModel is not null)
            _viewModel.PropertyChanged += OnViewModelChanged;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(QuickPickViewModel.IsOpen) && _viewModel?.IsOpen == true)
            Dispatcher.UIThread.Post(() => QueryBox.Focus(NavigationMethod.Pointer));

        if (e.PropertyName == nameof(QuickPickViewModel.SelectedItem) && _viewModel?.SelectedItem is { } item)
            Results.ScrollIntoView(item);
    }
}