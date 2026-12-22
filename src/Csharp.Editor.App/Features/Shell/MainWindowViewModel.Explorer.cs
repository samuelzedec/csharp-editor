using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Explorer;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.App.Features.Shell;

/// <summary>Ações de arquivo do explorer: criar, renomear, Lixeira, copiar caminho e mostrar no gerenciador de arquivos.</summary>
internal sealed partial class MainWindowViewModel
{
    private void RegisterExplorerCommands()
    {
        _commands.Register(CommandIds.ExplorerNewFile, "Novo arquivo…", _ => Explorer.BeginCreateAsync(isDirectory: false), _ => IsSolutionOpen && Explorer.CanCreate);
        _commands.Register(CommandIds.ExplorerNewFolder, "Nova pasta…", _ => Explorer.BeginCreateAsync(isDirectory: true), _ => IsSolutionOpen && Explorer.CanCreate);
        _commands.Register(
            CommandIds.ExplorerRename,
            "Renomear arquivo ou pasta…",
            _ =>
            {
                Explorer.BeginRename();
                return Task.CompletedTask;
            },
            _ => ExplorerViewModel.CanRename(Explorer.SelectedNode));
        _commands.Register(CommandIds.ExplorerTrash, "Mover para a Lixeira", _ => TrashSelectedAsync(), _ => ExplorerViewModel.CanRename(Explorer.SelectedNode));
        _commands.Register(CommandIds.ExplorerCopyPath, "Copiar caminho", _ => CopyExplorerPathAsync(relative: false), _ => Explorer.PathOf(Explorer.SelectedNode, relative: false) is not null);
        _commands.Register(CommandIds.ExplorerCopyRelativePath, "Copiar caminho relativo", _ => CopyExplorerPathAsync(relative: true), _ => Explorer.PathOf(Explorer.SelectedNode, relative: true) is not null);
        _commands.Register(CommandIds.ExplorerReveal, Explorer.RevealTitle, _ => RevealSelectedAsync(), _ => Explorer.PathOf(Explorer.SelectedNode, relative: false) is not null);
        _commands.Register(CommandIds.ExplorerEditConfirm, "Confirmar nome", _ => Explorer.ConfirmEditAsync(), _ => Explorer.Editing is not null);
        _commands.Register(
            CommandIds.ExplorerEditCancel,
            "Cancelar nome",
            _ =>
            {
                Explorer.CancelEdit();
                return Task.CompletedTask;
            },
            _ => Explorer.Editing is not null);
    }

    private void WireExplorerCommands()
    {
        Explorer.NewFileCommand = _commands.Command(CommandIds.ExplorerNewFile);
        Explorer.NewFolderCommand = _commands.Command(CommandIds.ExplorerNewFolder);
        Explorer.RenameCommand = _commands.Command(CommandIds.ExplorerRename);
        Explorer.TrashCommand = _commands.Command(CommandIds.ExplorerTrash);
        Explorer.CopyPathCommand = _commands.Command(CommandIds.ExplorerCopyPath);
        Explorer.CopyRelativePathCommand = _commands.Command(CommandIds.ExplorerCopyRelativePath);
        Explorer.RevealCommand = _commands.Command(CommandIds.ExplorerReveal);
        Explorer.FileActivated += (path, preview) => _ = OpenFileAsync(path, position: null, preview);
        Explorer.ItemMoved += FollowMovedItem;
        Explorer.ItemTrashed += CloseTrashedItem;
        Explorer.EditStarted += _ => _commands.RefreshAvailability();
        Explorer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ExplorerViewModel.SelectedNode))
                _commands.RefreshAvailability();
        };
    }

    private async Task TrashSelectedAsync()
    {
        if (Explorer.SelectedNode is not { IsFileSystemItem: true } node)
            return;

        var isFolder = node.Kind == FileTreeNodeKind.Folder;
        var unsaved = Editor.Tabs.Where(tab => tab.IsDirty && IsAtOrUnder(tab.FilePath, node.FullPath, isFolder)).ToList();
        var detail = unsaved.Count switch
        {
            0 => isFolder ? "A pasta e tudo o que ela contém vão para a Lixeira, de onde dá para recuperar." : "Dá para recuperar o arquivo pela Lixeira.",
            1 => $"As alterações não salvas em {unsaved[0].Title} serão perdidas.",
            _ => $"As alterações não salvas em {unsaved.Count} arquivos serão perdidas.",
        };

        if (!await _dialogs.ConfirmAsync("Mover para a Lixeira", $"Mover {node.Name} para a Lixeira?", detail, "Mover para a Lixeira"))
            return;

        var trashed = await Explorer.TrashAsync(node);
        if (trashed.IsFailure)
            _logger.LogWarning("Falha ao mover {Path} para a Lixeira: {Reason}", node.FullPath, trashed.Error.Message);
    }

    private async Task CopyExplorerPathAsync(bool relative)
    {
        if (_clipboard is not null && Explorer.PathOf(Explorer.SelectedNode, relative) is { } path)
            await _clipboard.SetTextAsync(path);
    }

    private async Task RevealSelectedAsync()
    {
        if (Explorer.PathOf(Explorer.SelectedNode, relative: false) is not { } path)
            return;

        var revealed = await ExplorerFiles.RevealAsync(path, CancellationToken.None);
        if (revealed.IsFailure)
            _logger.LogWarning("Falha ao mostrar {Path} no gerenciador de arquivos: {Reason}", path, revealed.Error.Message);
    }

    /// <summary>As abas do arquivo renomeado, ou dos arquivos dentro da pasta renomeada, passam para o novo caminho.</summary>
    private void FollowMovedItem(ExplorerItemMoved moved)
    {
        foreach (var tab in Editor.Tabs.Where(tab => IsAtOrUnder(tab.FilePath, moved.From, moved.IsDirectory)).ToList())
        {
            var to = moved.IsDirectory ? Path.Join(moved.To, Path.GetRelativePath(moved.From, tab.FilePath)) : moved.To;
            Editor.MoveTab(tab, to);
        }
    }

    private void CloseTrashedItem(ExplorerItemTrashed trashed)
    {
        foreach (var tab in Editor.Tabs.Where(tab => IsAtOrUnder(tab.FilePath, trashed.Path, trashed.IsDirectory)).ToList())
            Editor.CloseWithoutPrompt(tab);
    }

    private static bool IsAtOrUnder(string file, string path, bool isDirectory) =>
        isDirectory
            ? file.StartsWith(Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            : string.Equals(file, path, StringComparison.OrdinalIgnoreCase);
}