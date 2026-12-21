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
            _panel.RenameStarted -= OnRenameStarted;

        _panel = DataContext as TerminalPanelViewModel;
        if (_panel is not null)
            _panel.RenameStarted += OnRenameStarted;
    }

    /// <summary>Renomear: o campo aparece no lugar do nome do terminal, focado e com o texto selecionado.</summary>
    private void OnRenameStarted(TerminalInstanceViewModel instance) =>
        Dispatcher.UIThread.Post(() =>
        {
            var box = TabStrip.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(candidate => ReferenceEquals(candidate.DataContext, instance));
            if (box is null)
                return;

            box.Focus();
            box.SelectAll();
        }, DispatcherPriority.Input);
}