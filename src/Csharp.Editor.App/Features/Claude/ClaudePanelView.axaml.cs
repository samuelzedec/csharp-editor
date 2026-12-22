using Avalonia.Controls;
using Avalonia.Threading;

namespace Csharp.Editor.App.Features.Claude;

internal sealed partial class ClaudePanelView : UserControl
{
    private const double BottomTolerance = 24;

    private const double SendWidth = 28;
    private const string Compact = "Compact";

    private ClaudePanelViewModel? _viewModel;
    private bool _followsEnd = true;
    private double _fullApproveWidth;

    public ClaudePanelView()
    {
        InitializeComponent();
        Conversation.ScrollChanged += OnScrollChanged;
        Pickers.NaturalWidthChanged += () => Dispatcher.UIThread.Post(FitFooter, DispatcherPriority.Render);
        ComposerFooter.SizeChanged += (_, _) => FitFooter();
        AutoApprove.SizeChanged += (_, _) => FitFooter();
        DataContextChanged += (_, _) => Attach(DataContext as ClaudePanelViewModel);
    }

    private void Attach(ClaudePanelViewModel? viewModel)
    {
        if (_viewModel is not null)
        {
            _viewModel.FocusRequested -= FocusInput;
            _viewModel.ChoiceMade -= CloseChoices;
        }

        _viewModel = viewModel;
        if (viewModel is not null)
        {
            viewModel.FocusRequested += FocusInput;
            viewModel.ChoiceMade += CloseChoices;
        }
    }

    /// <summary>
    /// Rodapé estreito: "Aprovar edições" vira "Auto" quando os seletores não cabem inteiros ao lado do rótulo
    /// completo. A conta usa a largura do rótulo completo, então a troca não fica indo e voltando.
    /// </summary>
    private void FitFooter()
    {
        if (!AutoApprove.Classes.Contains(Compact) && AutoApprove.Bounds.Width > 0)
            _fullApproveWidth = AutoApprove.Bounds.Width + AutoApprove.Margin.Left + AutoApprove.Margin.Right;

        if (_fullApproveWidth == 0 || ComposerFooter.Bounds.Width == 0)
            return;

        AutoApprove.Classes.Set(Compact, Pickers.NaturalWidth + _fullApproveWidth + SendWidth > ComposerFooter.Bounds.Width);
    }

    private void CloseChoices()
    {
        AccountButton.Flyout?.Hide();
        ContextButton.Flyout?.Hide();
        ModelButton.Flyout?.Hide();
        EffortButton.Flyout?.Hide();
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