using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Csharp.Editor.App.Features.Explorer;

internal sealed partial class ExplorerView : UserControl
{
    private ExplorerViewModel? _explorer;

    public ExplorerView()
    {
        InitializeComponent();
        Tree.Tapped += OnTapped;
        Tree.DoubleTapped += OnDoubleTapped;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_explorer is not null)
        {
            _explorer.EditStarted -= OnEditStarted;
            _explorer.TreeChanged -= OnTreeChanged;
        }

        _explorer = DataContext as ExplorerViewModel;
        if (_explorer is not null)
        {
            _explorer.EditStarted += OnEditStarted;
            _explorer.TreeChanged += OnTreeChanged;
        }
    }

    private async void OnTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is ExplorerViewModel viewModel && e.Source is Control { DataContext: FileTreeNode node })
            await viewModel.OnClickedAsync(node);
    }

    private async void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is ExplorerViewModel viewModel && e.Source is Control { DataContext: FileTreeNode node })
            await viewModel.OnDoubleClickedAsync(node);
    }

    /// <summary>O campo de nome aparece focado; ao renomear um arquivo, só o nome fica selecionado, sem a extensão.</summary>
    private void OnEditStarted(FileTreeNode node)
    {
        Tree.ScrollIntoView(node);
        Dispatcher.UIThread.Post(() =>
        {
            var box = Tree.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(candidate => ReferenceEquals(candidate.DataContext, node));
            if (box is null)
                return;

            box.Focus();
            var dot = node.IsFile ? node.EditText.LastIndexOf('.') : -1;
            box.SelectionStart = 0;
            box.SelectionEnd = dot > 0 ? dot : node.EditText.Length;
        }, DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Recarregar a árvore troca os itens e o foco se perde; fechar o campo de nome também. O foco volta ao
    /// item selecionado, para o teclado seguir na árvore. Se ele estava em outro painel, fica lá.
    /// </summary>
    private void OnTreeChanged() =>
        Dispatcher.UIThread.Post(() =>
        {
            var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual;
            if (focused is not null && !Tree.IsVisualAncestorOf(focused))
                return;

            if (Tree.SelectedItem is { } selected && Tree.ContainerFromItem(selected) is { } container)
                container.Focus();
        }, DispatcherPriority.Loaded);

    /// <summary>Clicar fora grava o nome; se ele não servir, a edição é descartada.</summary>
    private async void OnEditLostFocus(object? sender, RoutedEventArgs e)
    {
        if (_explorer is null || sender is not Control { DataContext: FileTreeNode { IsEditing: true } node } || _explorer.Editing != node)
            return;

        if (string.IsNullOrWhiteSpace(node.EditText) || !await _explorer.ConfirmEditAsync())
            _explorer.CancelEdit();
    }
}