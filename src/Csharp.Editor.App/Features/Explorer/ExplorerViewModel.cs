using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Protocol.Roslyn;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.App.Features.Explorer;

/// <summary>
/// Explorer com dois modos (Solução e Sistema de arquivos). A árvore é uma lista plana virtualizada;
/// expandir insere os filhos logo abaixo do nó. Mudanças no disco recarregam a árvore preservando
/// expansão e seleção.
/// </summary>
internal sealed partial class ExplorerViewModel : ObservableObject, IDisposable
{
    private readonly IUiDispatcher? _dispatcher;
    private readonly IExplorerStateStore? _stateStore;
    private readonly ILogger _logger;
    private CancellationTokenSource _rootCancellation = new();
    private ExplorerWatcher? _watcher;
    private bool _stateLoaded;

    public ExplorerViewModel(IUiDispatcher? dispatcher = null, IExplorerStateStore? stateStore = null, ILogger<ExplorerViewModel>? logger = null)
    {
        _dispatcher = dispatcher;
        _stateStore = stateStore;
        _logger = logger ?? NullLogger<ExplorerViewModel>.Instance;
    }

    public ObservableCollection<FileTreeNode> Nodes { get; } = [];

    private Csharp.Editor.Core.Diagnostics.ErrorIndex _errors = Csharp.Editor.Core.Diagnostics.ErrorIndex.Empty;

    /// <summary>Ação de contexto "Abrir no terminal" (comando <c>terminal.openExternal</c>), ligada pelo shell.</summary>
    public System.Windows.Input.ICommand? OpenInTerminal { get; set; }

    public IReadOnlyList<ExplorerModeOption> ModeOptions => ExplorerModeOption.All;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedModeOption))]
    public partial ExplorerMode Mode { get; private set; } = ExplorerMode.Solution;

    public ExplorerModeOption SelectedModeOption
    {
        get => ExplorerModeOption.For(Mode);
        set
        {
            if (value is not null && value.Mode != Mode)
                _ = RunAsync(SetModeAsync(value.Mode));
        }
    }

    public SolutionTarget? Target { get; private set; }

    [ObservableProperty]
    public partial string RootName { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string? Notice { get; private set; }

    [ObservableProperty]
    public partial FileTreeNode? SelectedNode { get; set; }

    /// <summary>Clique simples por padrão; vira configuração do usuário no painel de configurações.</summary>
    public FolderClickMode FolderClickMode { get; set; } = FolderClickMode.SingleClick;

    /// <summary>Espera após a última mudança no disco antes de recarregar a árvore.</summary>
    public TimeSpan WatcherDebounce { get; init; } = TimeSpan.FromMilliseconds(300);

    /// <summary>Disparado quando um arquivo é ativado (duplo clique ou Enter).</summary>
    public event Action<string>? FileActivated;

    public async Task LoadAsync(SolutionTarget target)
    {
        if (!_stateLoaded && _stateStore is not null)
        {
            _stateLoaded = true;
            Mode = (await _stateStore.LoadAsync(CancellationToken.None)).Mode;
        }

        Target = target;
        RootName = target.DisplayName;
        await ReloadAsync(preserveState: false);
        StartWatching(target);
    }

    /// <summary>
    /// Atualiza o sublinhado de erro dos nós visíveis (e dos que entrarem depois). Só os nós cujo estado
    /// muda notificam a UI; a árvore virtualizada não é refeita.
    /// </summary>
    public void ApplyErrors(Csharp.Editor.Core.Diagnostics.ErrorIndex errors)
    {
        _errors = errors;
        foreach (var node in Nodes)
            node.HasErrors = node.ComputeHasErrors(errors);
    }

    public void Clear()
    {
        _errors = Csharp.Editor.Core.Diagnostics.ErrorIndex.Empty;
        StopWatching();
        _rootCancellation.Cancel();
        Nodes.Clear();
        Target = null;
        RootName = string.Empty;
        Notice = null;
    }

    [RelayCommand]
    public Task ToggleViewAsync() =>
        SetModeAsync(Mode == ExplorerMode.Solution ? ExplorerMode.FileSystem : ExplorerMode.Solution);

    public async Task SetModeAsync(ExplorerMode mode)
    {
        if (mode == Mode)
            return;

        Mode = mode;
        if (_stateStore is not null)
            await _stateStore.SaveAsync(new ExplorerState(mode), CancellationToken.None);

        if (Target is not null)
            await ReloadAsync(preserveState: false);
    }

    /// <summary>Recarrega a árvore do disco mantendo pastas abertas e a seleção.</summary>
    public Task RefreshAsync() => Target is null ? Task.CompletedTask : ReloadAsync(preserveState: true);

    [RelayCommand]
    public async Task ActivateAsync(FileTreeNode? node)
    {
        node ??= SelectedNode;
        if (node is null)
            return;

        if (node.IsFile)
            FileActivated?.Invoke(node.FullPath);
        else
            await ToggleAsync(node);
    }

    public Task OnClickedAsync(FileTreeNode node) =>
        !node.IsFile && FolderClickMode == FolderClickMode.SingleClick ? ToggleAsync(node) : Task.CompletedTask;

    public Task OnDoubleClickedAsync(FileTreeNode node) =>
        !node.IsFile && FolderClickMode == FolderClickMode.SingleClick ? Task.CompletedTask : ActivateAsync(node);

    public async Task ToggleAsync(FileTreeNode node)
    {
        if (!node.IsExpandable || node.IsLoading)
            return;

        if (node.IsExpanded)
            Collapse(node);
        else
            await ExpandAsync(node, _rootCancellation.Token);
    }

    /// <summary>
    /// Seleciona o arquivo na árvore, expandindo os ancestrais necessários
    /// (base do comando <c>explorer.revealActiveFile</c>). Devolve <c>false</c> se o arquivo não estiver na árvore.
    /// </summary>
    public async Task<bool> RevealAsync(string filePath)
    {
        var cancellationToken = _rootCancellation.Token;
        var path = Path.GetFullPath(filePath);
        while (!cancellationToken.IsCancellationRequested)
        {
            if (Nodes.FirstOrDefault(node => node.IsFile && SamePath(node.FullPath, path)) is { } match)
            {
                SelectedNode = match;
                return true;
            }

            var ancestor = Nodes.FirstOrDefault(node => node.IsExpandable && !node.IsExpanded && Contains(node, path));
            if (ancestor is null)
                return false;

            await ExpandAsync(ancestor, cancellationToken);
            if (!ancestor.IsExpanded)
                return false;
        }

        return false;
    }

    private async Task ReloadAsync(bool preserveState)
    {
        var target = Target!;
        var expanded = preserveState ? Nodes.Where(node => node.IsExpanded).Select(node => node.Key).ToHashSet() : null;
        var selected = preserveState ? SelectedNode?.Key : null;

        await _rootCancellation.CancelAsync();
        _rootCancellation = new CancellationTokenSource();
        var cancellationToken = _rootCancellation.Token;

        IReadOnlyList<FileTreeNode> roots;
        try
        {
            if (Mode == ExplorerMode.Solution)
            {
                var tree = await SolutionTreeBuilder.BuildAsync(target, cancellationToken);
                if (tree.Error is not null)
                    LogSolutionReadFailed(_logger, target.SolutionPath, tree.Error);

                Notice = tree.Error is null ? null : $"Não foi possível ler a solução: {tree.Error}";
                roots = [tree.Root];
            }
            else
            {
                Notice = null;
                roots = await FileTreeLoader.LoadChildrenAsync(target.RootDirectory, depth: 0, nest: false, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (cancellationToken.IsCancellationRequested)
            return;

        Nodes.Clear();
        foreach (var root in roots)
        {
            root.HasErrors = root.ComputeHasErrors(_errors);
            Nodes.Add(root);
        }

        if (expanded is null)
        {
            if (Mode == ExplorerMode.Solution && Nodes.Count > 0)
                await ExpandAsync(Nodes[0], cancellationToken);
            return;
        }

        for (var i = 0; i < Nodes.Count && !cancellationToken.IsCancellationRequested; i++)
        {
            if (!Nodes[i].IsExpanded && expanded.Contains(Nodes[i].Key))
                await ExpandAsync(Nodes[i], cancellationToken);
        }

        SelectedNode = selected is null ? null : Nodes.FirstOrDefault(node => node.Key == selected);
    }

    private async Task ExpandAsync(FileTreeNode node, CancellationToken cancellationToken)
    {
        if (node.IsExpanded || node.IsLoading || !node.IsExpandable)
            return;

        node.IsLoading = true;
        try
        {
            var children = node.PresetChildren
                ?? (node.ContentDirectory is { } directory
                    ? await FileTreeLoader.LoadChildrenAsync(directory, node.Depth + 1, nest: Mode == ExplorerMode.Solution, cancellationToken)
                    : []);

            var index = Nodes.IndexOf(node);
            if (cancellationToken.IsCancellationRequested || index < 0)
                return;

            for (var i = 0; i < children.Count; i++)
            {
                children[i].HasErrors = children[i].ComputeHasErrors(_errors);
                Nodes.Insert(index + 1 + i, children[i]);
            }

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
        {
            Nodes[index + 1].IsExpanded = false;
            Nodes.RemoveAt(index + 1);
        }

        node.IsExpanded = false;
    }

    private static bool Contains(FileTreeNode node, string path)
    {
        if (node.ContentDirectory is { } directory)
            return path.StartsWith(Path.TrimEndingDirectorySeparator(directory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        return node.PresetChildren?.Any(child => (child.IsFile && SamePath(child.FullPath, path)) || Contains(child, path)) ?? false;
    }

    private static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void StartWatching(SolutionTarget target)
    {
        StopWatching();
        if (_dispatcher is not { } dispatcher)
            return;

        var root = Path.TrimEndingDirectorySeparator(target.RootDirectory) + Path.DirectorySeparatorChar;
        var projectDirectories = target.ProjectPaths.Select(Path.GetDirectoryName).OfType<string>();
        if (Nodes.FirstOrDefault()?.PresetChildren is { } children)
            projectDirectories = projectDirectories.Concat(Flatten(children).Select(node => node.ContentDirectory).OfType<string>());

        var outsideRoot = projectDirectories.Where(directory => !directory.StartsWith(root, StringComparison.OrdinalIgnoreCase));
        _watcher = new ExplorerWatcher(
            [target.RootDirectory, .. outsideRoot],
            WatcherDebounce,
            () => dispatcher.Post(() => _ = RunAsync(RefreshAsync())));
    }

    private static IEnumerable<FileTreeNode> Flatten(IEnumerable<FileTreeNode> nodes) =>
        nodes.SelectMany(node => (node.PresetChildren is { } children ? Flatten(children) : []).Prepend(node));

    private void StopWatching()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    private async Task RunAsync(Task task)
    {
        try
        {
            await task;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogExplorerFailed(_logger, exception);
        }
    }

    public void Dispose()
    {
        StopWatching();
        _rootCancellation.Cancel();
        _rootCancellation.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Não foi possível ler a solução {SolutionPath}: {Reason}")]
    private static partial void LogSolutionReadFailed(ILogger logger, string? solutionPath, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha ao atualizar o explorer")]
    private static partial void LogExplorerFailed(ILogger logger, Exception exception);
}