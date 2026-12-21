using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Csharp.Editor.App.Features.Explorer;

internal sealed partial class ExplorerViewModel : ObservableObject
{
    private CancellationTokenSource _rootCancellation = new();

    public ObservableCollection<FileTreeNode> Nodes { get; } = [];

    [ObservableProperty]
    public partial string? RootDirectory { get; private set; }

    [ObservableProperty]
    public partial string RootName { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial FileTreeNode? SelectedNode { get; set; }

    /// <summary>Clique simples por padrão; vira configuração do usuário no painel de configurações.</summary>
    public FolderClickMode FolderClickMode { get; set; } = FolderClickMode.SingleClick;

    /// <summary>Disparado quando um arquivo é ativado (duplo clique ou Enter).</summary>
    public event Action<string>? FileActivated;

    public async Task LoadRootAsync(string directory)
    {
        await _rootCancellation.CancelAsync();
        _rootCancellation = new CancellationTokenSource();
        var cancellationToken = _rootCancellation.Token;

        Nodes.Clear();
        RootDirectory = directory;
        RootName = Path.GetFileName(directory);

        var children = await FileTreeLoader.LoadChildrenAsync(directory, depth: 0, cancellationToken);
        if (cancellationToken.IsCancellationRequested)
            return;

        foreach (var child in children)
            Nodes.Add(child);
    }

    public void Clear()
    {
        _rootCancellation.Cancel();
        Nodes.Clear();
        RootDirectory = null;
        RootName = string.Empty;
    }

    [RelayCommand]
    public async Task ActivateAsync(FileTreeNode? node)
    {
        node ??= SelectedNode;
        if (node is null)
            return;

        if (node.IsDirectory)
            await ToggleAsync(node);
        else
            FileActivated?.Invoke(node.FullPath);
    }

    public Task OnClickedAsync(FileTreeNode node) =>
        node.IsDirectory && FolderClickMode == FolderClickMode.SingleClick ? ToggleAsync(node) : Task.CompletedTask;

    public Task OnDoubleClickedAsync(FileTreeNode node) =>
        node.IsDirectory && FolderClickMode == FolderClickMode.SingleClick ? Task.CompletedTask : ActivateAsync(node);

    public async Task ToggleAsync(FileTreeNode node)
    {
        if (!node.IsDirectory || node.IsLoading)
            return;

        if (node.IsExpanded)
        {
            Collapse(node);
            return;
        }

        node.IsLoading = true;
        try
        {
            var cancellationToken = _rootCancellation.Token;
            var children = await FileTreeLoader.LoadChildrenAsync(node.FullPath, node.Depth + 1, cancellationToken);
            var index = Nodes.IndexOf(node);
            if (cancellationToken.IsCancellationRequested || index < 0)
                return;

            for (var i = 0; i < children.Count; i++)
                Nodes.Insert(index + 1 + i, children[i]);

            node.IsExpanded = true;
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            node.IsLoading = false;
        }
    }

    private void Collapse(FileTreeNode node)
    {
        var index = Nodes.IndexOf(node);
        while (index + 1 < Nodes.Count && Nodes[index + 1].Depth > node.Depth)
            Nodes.RemoveAt(index + 1);

        node.IsExpanded = false;
    }
}