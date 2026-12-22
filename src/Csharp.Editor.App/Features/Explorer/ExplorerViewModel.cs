using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Common;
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
    private readonly IFileTrash _trash;
    private CancellationTokenSource _rootCancellation = new();
    private ExplorerWatcher? _watcher;
    private bool _stateLoaded;
    private bool _refreshPending;
    private bool _committing;
    private FileTreeNode? _selectionBeforeEdit;

    public ExplorerViewModel(IUiDispatcher? dispatcher = null, IExplorerStateStore? stateStore = null, ILogger<ExplorerViewModel>? logger = null, IFileTrash? trash = null)
    {
        _dispatcher = dispatcher;
        _stateStore = stateStore;
        _logger = logger ?? NullLogger<ExplorerViewModel>.Instance;
        _trash = trash ?? new SystemFileTrash();
    }

    public ObservableCollection<FileTreeNode> Nodes { get; } = [];

    private Csharp.Editor.Core.Diagnostics.ErrorIndex _errors = Csharp.Editor.Core.Diagnostics.ErrorIndex.Empty;

    /// <summary>Ação de contexto "Abrir no terminal" (comando <c>terminal.openExternal</c>), ligada pelo shell.</summary>
    public System.Windows.Input.ICommand? OpenInTerminal { get; set; }

    /// <summary>Ações do menu de contexto (comandos <c>explorer.*</c>), ligadas pelo shell.</summary>
    public System.Windows.Input.ICommand? NewFileCommand { get; set; }
    public System.Windows.Input.ICommand? NewFolderCommand { get; set; }
    public System.Windows.Input.ICommand? RenameCommand { get; set; }
    public System.Windows.Input.ICommand? TrashCommand { get; set; }
    public System.Windows.Input.ICommand? CopyPathCommand { get; set; }
    public System.Windows.Input.ICommand? CopyRelativePathCommand { get; set; }
    public System.Windows.Input.ICommand? RevealCommand { get; set; }

    public string RevealTitle { get; } = ExplorerFiles.RevealTitle(Terminal.ExternalTerminal.CurrentPlatform);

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

    /// <summary>Com um clique, o arquivo abre numa aba de prévia e a pasta abre ou fecha; com dois, nada muda no primeiro clique.</summary>
    public FolderClickMode FolderClickMode { get; set; } = FolderClickMode.SingleClick;

    /// <summary>Item cujo nome está sendo digitado (renomear, novo arquivo, nova pasta).</summary>
    public FileTreeNode? Editing { get; private set; }

    /// <summary>Espera após a última mudança no disco antes de recarregar a árvore.</summary>
    public TimeSpan WatcherDebounce { get; init; } = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// Um arquivo foi aberto pelo explorer. O segundo argumento diz se é prévia (um clique) ou aba fixa
    /// (dois cliques, Enter ou arquivo recém-criado).
    /// </summary>
    public event Action<string, bool>? FileActivated;

    /// <summary>O campo de nome apareceu no item: a view o foca e seleciona o texto.</summary>
    public event Action<FileTreeNode>? EditStarted;

    /// <summary>
    /// A árvore foi refeita (recarga do disco) ou o campo de nome fechou: a view devolve o foco ao item
    /// selecionado, que pode ser um item novo.
    /// </summary>
    public event Action? TreeChanged;

    /// <summary>Um arquivo ou pasta foi renomeado no disco pelo explorer.</summary>
    public event Action<ExplorerItemMoved>? ItemMoved;

    /// <summary>Um arquivo ou pasta foi para a Lixeira pelo explorer.</summary>
    public event Action<ExplorerItemTrashed>? ItemTrashed;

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
        DropEdit();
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

    /// <summary>
    /// Recarrega a árvore do disco mantendo pastas abertas e a seleção. Enquanto um nome é digitado, a
    /// recarga espera o fim da edição, para o campo não sumir.
    /// </summary>
    public Task RefreshAsync()
    {
        if (Target is null)
            return Task.CompletedTask;

        if (Editing is not null)
        {
            _refreshPending = true;
            return Task.CompletedTask;
        }

        _refreshPending = false;
        return ReloadAsync(preserveState: true);
    }

    [RelayCommand]
    public async Task ActivateAsync(FileTreeNode? node)
    {
        node ??= SelectedNode;
        if (node is null)
            return;

        if (node.IsFile)
            FileActivated?.Invoke(node.FullPath, false);
        else if (!node.IsDraft)
            await ToggleAsync(node);
    }

    public Task OnClickedAsync(FileTreeNode node)
    {
        if (node.IsEditing || FolderClickMode != FolderClickMode.SingleClick)
            return Task.CompletedTask;

        if (!node.IsFile)
            return ToggleAsync(node);

        FileActivated?.Invoke(node.FullPath, true);
        return Task.CompletedTask;
    }

    public Task OnDoubleClickedAsync(FileTreeNode node)
    {
        if (node.IsEditing)
            return Task.CompletedTask;

        if (!node.IsFile)
            return FolderClickMode == FolderClickMode.DoubleClick ? ToggleAsync(node) : Task.CompletedTask;

        FileActivated?.Invoke(node.FullPath, false);
        return Task.CompletedTask;
    }

    /// <summary>Dá para criar um item novo: há algo aberto no explorer.</summary>
    public bool CanCreate => Target is not null;

    public static bool CanRename(FileTreeNode? node) => node is { IsFileSystemItem: true };

    /// <summary>Caminho para copiar: absoluto ou relativo à raiz da solução. Pasta de solução não tem caminho.</summary>
    public string? PathOf(FileTreeNode? node, bool relative)
    {
        if (node is null || node.IsDraft || node.Kind == FileTreeNodeKind.SolutionFolder)
            return null;

        return relative && Target is { } target ? Path.GetRelativePath(target.RootDirectory, node.FullPath) : node.FullPath;
    }

    /// <summary>
    /// Põe uma linha provisória com o campo de nome dentro da pasta do item selecionado (ou da raiz), para
    /// criar um arquivo ou pasta. O item só vai para o disco ao confirmar o nome.
    /// </summary>
    public async Task BeginCreateAsync(bool isDirectory)
    {
        if (Target is not { } target)
            return;

        CancelEdit();
        var anchor = SelectedNode;
        var container = anchor is { IsFile: false, FolderPath: not null } ? anchor : anchor is null ? null : ContainerOf(anchor);
        if (container is { IsExpandable: true, IsExpanded: false })
            await ExpandAsync(container, _rootCancellation.Token);

        var index = container is null ? 0 : Nodes.IndexOf(container) + 1;
        if (index < 0)
            return;

        var directory = container?.FolderPath ?? target.RootDirectory;
        var kind = isDirectory ? FileTreeNodeKind.Folder : FileTreeNodeKind.File;
        var draft = new FileTreeNode(directory, kind, container is null ? 0 : container.Depth + 1, name: string.Empty) { IsDraft = true };
        Nodes.Insert(index, draft);
        StartEdit(draft, string.Empty);
    }

    /// <summary>Mostra o campo de nome no próprio item, com o nome atual.</summary>
    public void BeginRename(FileTreeNode? node = null)
    {
        node ??= SelectedNode;
        if (!CanRename(node))
            return;

        CancelEdit();
        StartEdit(node!, node!.Name);
    }

    /// <summary>
    /// Grava o nome digitado: cria o item novo ou renomeia o existente. Nome inválido ou repetido deixa o
    /// campo aberto, com o motivo em <see cref="FileTreeNode.EditError"/>.
    /// </summary>
    public async Task<bool> ConfirmEditAsync()
    {
        if (Editing is not { } node || _committing)
            return false;

        var isDirectory = node.Kind == FileTreeNodeKind.Folder;
        if (!node.IsDraft && string.Equals(node.EditText.Trim(), node.Name, StringComparison.Ordinal))
        {
            CancelEdit();
            return true;
        }


        var directory = node.IsDraft ? node.FullPath : Path.GetDirectoryName(node.FullPath)!;
        var path = ExplorerFiles.Validate(directory, node.EditText, node.IsDraft ? null : node.FullPath);
        if (path.IsFailure)
        {
            node.EditError = path.Error.Message;
            return false;
        }

        _committing = true;
        try
        {
            var written = node.IsDraft
                ? await ExplorerFiles.CreateAsync(path.Value, isDirectory, CancellationToken.None)
                : await ExplorerFiles.MoveAsync(node.FullPath, path.Value, isDirectory, CancellationToken.None);
            if (written.IsFailure)
            {
                node.EditError = written.Error.Message;
                return false;
            }
        }
        finally
        {
            _committing = false;
        }

        DropEdit();
        if (node.IsDraft)
            Nodes.Remove(node);
        else
            ItemMoved?.Invoke(new ExplorerItemMoved(node.FullPath, path.Value, isDirectory));

        await RefreshAsync();
        await RevealAsync(path.Value);
        if (node.IsDraft && !isDirectory)
            FileActivated?.Invoke(path.Value, false);
        else
            TreeChanged?.Invoke();

        return true;
    }

    /// <summary>Fecha o campo de nome sem mudar nada; a linha provisória de um item novo some.</summary>
    public void CancelEdit()
    {
        if (Editing is not { } node || _committing)
            return;

        DropEdit();
        if (node.IsDraft)
        {
            Nodes.Remove(node);
            SelectedNode = _selectionBeforeEdit is { } previous && Nodes.Contains(previous) ? previous : null;
        }

        if (_refreshPending)
            _ = RunAsync(RefreshAsync());

        TreeChanged?.Invoke();
    }

    /// <summary>Manda o item para a Lixeira. Quem chama já confirmou com o usuário.</summary>
    public async Task<Result> TrashAsync(FileTreeNode node)
    {
        if (!node.IsFileSystemItem)
            return Result.Success();

        var trashed = await _trash.MoveToTrashAsync(node.FullPath, CancellationToken.None);
        if (trashed.IsFailure)
        {
            Notice = trashed.Error.Message;
            return trashed;
        }

        ItemTrashed?.Invoke(new ExplorerItemTrashed(node.FullPath, node.Kind == FileTreeNodeKind.Folder));
        var index = Nodes.IndexOf(node);
        await RefreshAsync();
        if (index >= 0 && Nodes.Count > 0)
            SelectedNode = Nodes[Math.Min(index, Nodes.Count - 1)];

        return Result.Success();
    }

    private void StartEdit(FileTreeNode node, string text)
    {
        _selectionBeforeEdit = SelectedNode;
        Editing = node;
        node.EditText = text;
        node.EditError = null;
        node.IsEditing = true;
        SelectedNode = node;
        EditStarted?.Invoke(node);
    }

    private void DropEdit()
    {
        if (Editing is not { } node)
            return;

        Editing = null;
        node.IsEditing = false;
        node.EditError = null;
    }

    /// <summary>Pasta mais próxima acima do nó na árvore (pula arquivos com aninhados e pastas de solução).</summary>
    private FileTreeNode? ContainerOf(FileTreeNode node)
    {
        var depth = node.Depth;
        for (var i = Nodes.IndexOf(node) - 1; i >= 0; i--)
        {
            if (Nodes[i].Depth >= depth)
                continue;

            if (Nodes[i] is { IsFile: false, FolderPath: not null } container)
                return container;

            depth = Nodes[i].Depth;
        }

        return null;
    }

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
            if (Nodes.FirstOrDefault(node => node.Kind is FileTreeNodeKind.File or FileTreeNodeKind.Folder && !node.IsDraft && SamePath(node.FullPath, path)) is { } match)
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
        _refreshPending = false;
        DropEdit();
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
        TreeChanged?.Invoke();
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