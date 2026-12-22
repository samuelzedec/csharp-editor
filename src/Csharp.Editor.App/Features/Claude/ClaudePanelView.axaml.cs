using Avalonia.Controls;
using Avalonia.Threading;

namespace Csharp.Editor.App.Features.Claude;

internal sealed partial class ClaudePanelView : UserControl
{
    private const double BottomTolerance = 24;

    private ClaudePanelViewModel? _viewModel;
    private bool _followsEnd = true;

    public ClaudePanelView()
    {
        InitializeComponent();
        Conversation.ScrollChanged += OnScrollChanged;
        DataContextChanged += (_, _) => Attach(DataContext as ClaudePanelViewModel);
    }

    private void Attach(ClaudePanelViewModel? viewModel)
    {
        if (_viewModel is not null)
        {
            _viewModel.FocusRequested -= FocusInput;
            _viewModel.PropertyChanged -= OnViewModelChanged;
        }

        _viewModel = viewModel;
        if (viewModel is not null)
        {
            viewModel.FocusRequested += FocusInput;
            viewModel.PropertyChanged += OnViewModelChanged;
        }
    }

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ClaudePanelViewModel.Account))
            AccountButton.Flyout?.Hide();
    }

    private void FocusInput() => Dispatcher.UIThread.Post(() =>
    {
        ComposerInput.Focus();
        ComposerInput.CaretIndex = ComposerInput.Text?.Length ?? 0;
    }, DispatcherPriority.Input);

    /// <summary>
    /// Acompanha a resposta enquanto o usuário está no fim da conversa. Se ele rolou para cima, a posição
    /// fica onde está.
    /// </summary>
    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentDelta.Y != 0 || e.ViewportDelta.Y != 0)
        {
            if (_followsEnd)
                Conversation.ScrollToEnd();

            return;
        }

        _followsEnd = Conversation.Offset.Y >= Conversation.Extent.Height - Conversation.Viewport.Height - BottomTolerance;
    }
}