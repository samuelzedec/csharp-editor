using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Editing;
using Csharp.Editor.Core.Text;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>Aplica edições simultâneas (todas relativas ao texto atual) num buffer do AvaloniaEdit.</summary>
internal static class BufferEdits
{
    /// <summary>Na UI thread. Dentro de um <c>BeginUpdate</c> do chamador, vira um único desfazer.</summary>
    public static Result Apply(AvaloniaEdit.Document.TextDocument document, IReadOnlyList<TextChange> edits)
    {
        var resolved = TextEdits.Resolve(new DocumentText(document.Text), edits);
        if (resolved.IsFailure)
            return resolved.Error;

        var delta = 0;
        foreach (var edit in resolved.Value!)
        {
            document.Replace(edit.Offset + delta, edit.Length, edit.Text);
            delta += edit.Text.Length - edit.Length;
        }

        return Result.Success();
    }
}

/// <summary>
/// Aplica um <see cref="WorkspaceChange"/> (formatar, ações rápidas, rename, <c>workspace/applyEdit</c>).
/// Tudo ou nada: primeiro simula a edição inteira (versões, sobreposição, existência de arquivos); só
/// então aplica. Abas abertas recebem a edição no buffer num único desfazer e seguem pela sincronização
/// normal; arquivos fechados são gravados em disco (o watcher do servidor os detecta).
/// </summary>
internal sealed partial class WorkspaceEditApplier(EditorWorkspaceViewModel workspace, IUiDispatcher ui, ILogger<WorkspaceEditApplier>? logger = null)
{
    public const string VersionMismatchCode = "workspace_edit.version_mismatch";
    public const string FileConflictCode = "workspace_edit.file_conflict";

    private readonly ILogger _logger = logger ?? NullLogger<WorkspaceEditApplier>.Instance;

    public async Task<Result> ApplyAsync(WorkspaceChange change, CancellationToken cancellationToken)
    {
        if (change.IsEmpty)
            return Result.Success();

        var open = await OnUiAsync(() => workspace.Tabs.ToDictionary(
            tab => Normalize(tab.FilePath),
            tab => new OpenSnapshot(tab, tab.Version, tab.Document.Text, tab.IsDirty),
            StringComparer.OrdinalIgnoreCase));

        var plan = await Task.Run(() => PlanAsync(change, open, cancellationToken), cancellationToken);
        if (plan.IsFailure)
        {
            LogRejected(_logger, plan.Error.Message);
            return plan.Error;
        }

        var buffers = await OnUiAsync(() => ApplyBuffers(plan.Value!));
        if (buffers.IsFailure)
        {
            LogRejected(_logger, buffers.Error.Message);
            return buffers.Error;
        }

        try
        {
            await Task.Run(() => ApplyDiskAsync(plan.Value!, cancellationToken), cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogDiskFailed(_logger, exception);
            return Error.Failure($"Não foi possível gravar a edição em disco: {exception.Message}", "workspace_edit.io");
        }

        await OnUiAsync(() => ApplyTabMoves(plan.Value!));
        return Result.Success();
    }

    private static async Task<Result<Plan>> PlanAsync(WorkspaceChange change, Dictionary<string, OpenSnapshot> open, CancellationToken cancellationToken)
    {
        var plan = new Plan();
        var exists = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var closedText = new Dictionary<string, ClosedFile>(StringComparer.OrdinalIgnoreCase);
        var openText = open.ToDictionary(pair => pair.Key, pair => pair.Value.Text, StringComparer.OrdinalIgnoreCase);
        var openAt = new Dictionary<string, OpenSnapshot>(open, StringComparer.OrdinalIgnoreCase);

        bool Exists(string path) => exists.TryGetValue(path, out var value) ? value : File.Exists(path) || Directory.Exists(path);

        foreach (var operation in change.Operations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (operation)
            {
                case DocumentEdits edits:
                    {
                        if (edits.Uri.ToFilePath() is not { IsSuccess: true } pathResult)
                            return Error.Validation($"Edição para um endereço que não é arquivo: {edits.Uri}.", FileConflictCode);

                        var path = Normalize(pathResult.Value!);
                        if (openAt.TryGetValue(path, out var snapshot))
                        {
                            if (edits.ExpectedVersion is { } expected && expected != snapshot.Version)
                                return Error.Conflict($"{Path.GetFileName(path)} mudou (versão {snapshot.Version}, a edição era para a {expected}).", VersionMismatchCode);

                            var applied = TextEdits.Apply(new DocumentText(openText[path]), edits.Edits);
                            if (applied.IsFailure)
                                return applied.Error;

                            openText[path] = applied.Value!;
                            plan.Steps.Add(new BufferEdit(snapshot.Document, edits.Edits));
                            break;
                        }

                        if (!closedText.TryGetValue(path, out var closed))
                        {
                            if (!Exists(path))
                                return Error.NotFound($"Arquivo para editar não existe: {path}.", FileConflictCode);

                            var content = await EditorFile.ReadAsync(path, cancellationToken);
                            if (content.IsFailure)
                                return content.Error;

                            closed = new ClosedFile(content.Value!.Text, content.Value.Encoding);
                        }

                        var result = TextEdits.Apply(new DocumentText(closed.Text), edits.Edits);
                        if (result.IsFailure)
                            return result.Error;

                        closedText[path] = closed with { Text = result.Value!, Changed = true };
                        break;
                    }

                case CreateFileOperation create:
                    {
                        var path = PathOf(create.Uri);
                        if (path.IsFailure)
                            return path.Error;

                        if (Exists(path.Value!))
                        {
                            if (create.IgnoreIfExists && !create.Overwrite)
                                break;
                            if (!create.Overwrite || openAt.ContainsKey(path.Value!))
                                return Error.Conflict($"Arquivo já existe: {path.Value}.", FileConflictCode);
                        }

                        plan.Steps.Add(new DiskCreate(path.Value!));
                        exists[path.Value!] = true;
                        closedText[path.Value!] = new ClosedFile(string.Empty, null) { Changed = false };
                        break;
                    }

                case RenameFileOperation rename:
                    {
                        var from = PathOf(rename.OldUri);
                        var to = PathOf(rename.NewUri);
                        if (from.IsFailure || to.IsFailure)
                            return (from.IsFailure ? from.Error : to.Error)!;

                        if (!Exists(from.Value!))
                            return Error.NotFound($"Arquivo para renomear não existe: {from.Value}.", FileConflictCode);

                        if (Exists(to.Value!) && !string.Equals(from.Value, to.Value, StringComparison.OrdinalIgnoreCase))
                        {
                            if (rename.IgnoreIfExists && !rename.Overwrite)
                                break;
                            if (!rename.Overwrite || openAt.ContainsKey(to.Value!))
                                return Error.Conflict($"Destino do rename já existe: {to.Value}.", FileConflictCode);
                        }

                        plan.Steps.Add(new DiskRename(from.Value!, to.Value!));
                        exists[from.Value!] = false;
                        exists[to.Value!] = true;
                        if (closedText.Remove(from.Value!, out var moved))
                            closedText[to.Value!] = moved;
                        if (openAt.Remove(from.Value!, out var tab))
                        {
                            openAt[to.Value!] = tab;
                            openText[to.Value!] = openText[from.Value!];
                            openText.Remove(from.Value!);
                            plan.Steps.Add(new TabMove(tab.Document, to.Value!));
                        }

                        break;
                    }

                case DeleteFileOperation delete:
                    {
                        var path = PathOf(delete.Uri);
                        if (path.IsFailure)
                            return path.Error;

                        if (!Exists(path.Value!))
                        {
                            if (delete.IgnoreIfNotExists)
                                break;
                            return Error.NotFound($"Arquivo para apagar não existe: {path.Value}.", FileConflictCode);
                        }

                        if (openAt.TryGetValue(path.Value!, out var tab))
                        {
                            if (tab.IsDirty)
                                return Error.Conflict($"{Path.GetFileName(path.Value)} tem alterações não salvas e seria apagado.", FileConflictCode);

                            openAt.Remove(path.Value!);
                            plan.Steps.Add(new TabClose(tab.Document));
                        }

                        plan.Steps.Add(new DiskDelete(path.Value!));
                        exists[path.Value!] = false;
                        closedText.Remove(path.Value!);
                        break;
                    }
            }
        }

        plan.Versions.AddRange(open.Values.Select(snapshot => (snapshot.Document, snapshot.Version)));
        foreach (var (path, file) in closedText)
        {
            if (file.Changed)
                plan.Writes.Add(new DiskWrite(path, file.Text, file.Encoding));
        }

        return plan;
    }

    /// <summary>Na UI thread: confere que nenhuma aba mudou desde a simulação e aplica as edições nos buffers.</summary>
    private static Result ApplyBuffers(Plan plan)
    {
        foreach (var (document, version) in plan.Versions)
        {
            if (document.Version != version)
                return Error.Conflict($"{document.Title} mudou enquanto a edição era preparada.", VersionMismatchCode);
        }

        var edited = plan.Steps.OfType<BufferEdit>().Select(step => step.Document).Distinct().ToList();
        foreach (var document in edited)
            document.Document.BeginUpdate();

        try
        {
            foreach (var step in plan.Steps.OfType<BufferEdit>())
                BufferEdits.Apply(step.Document.Document, step.Edits);
        }
        finally
        {
            foreach (var document in edited)
                document.Document.EndUpdate();
        }

        return Result.Success();
    }

    private static async Task ApplyDiskAsync(Plan plan, CancellationToken cancellationToken)
    {
        foreach (var step in plan.Steps)
        {
            switch (step)
            {
                case DiskCreate create:
                    Directory.CreateDirectory(Path.GetDirectoryName(create.Path)!);
                    await File.WriteAllTextAsync(create.Path, string.Empty, cancellationToken);
                    break;
                case DiskRename rename:
                    Directory.CreateDirectory(Path.GetDirectoryName(rename.To)!);
                    if (Directory.Exists(rename.From))
                        Directory.Move(rename.From, rename.To);
                    else
                        File.Move(rename.From, rename.To, overwrite: true);
                    break;
                case DiskDelete delete:
                    if (Directory.Exists(delete.Path))
                        Directory.Delete(delete.Path, recursive: true);
                    else
                        File.Delete(delete.Path);
                    break;
            }
        }

        foreach (var write in plan.Writes)
            await EditorFile.WriteAsync(write.Path, write.Text, write.Encoding ?? new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken);
    }

    private void ApplyTabMoves(Plan plan)
    {
        foreach (var step in plan.Steps)
        {
            switch (step)
            {
                case TabMove move:
                    workspace.MoveTab(move.Document, move.To);
                    break;
                case TabClose close:
                    workspace.CloseWithoutPrompt(close.Document);
                    break;
            }
        }
    }

    private Task<T> OnUiAsync<T>(Func<T> action)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(() =>
        {
            try
            {
                completion.SetResult(action());
            }
            catch (Exception exception)
            {
                completion.SetException(exception);
            }
        });
        return completion.Task;
    }

    private Task OnUiAsync(Action action) => OnUiAsync(() =>
    {
        action();
        return true;
    });

    private static Result<string> PathOf(DocumentUri uri) =>
        uri.ToFilePath() is { IsSuccess: true } path
            ? Normalize(path.Value!)
            : Error.Validation($"Operação para um endereço que não é arquivo: {uri}.", FileConflictCode);

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private sealed record OpenSnapshot(EditorDocumentViewModel Document, int Version, string Text, bool IsDirty);

    private sealed record ClosedFile(string Text, System.Text.Encoding? Encoding)
    {
        public bool Changed { get; init; }
    }

    private abstract record Step;

    private sealed record BufferEdit(EditorDocumentViewModel Document, IReadOnlyList<TextChange> Edits) : Step;

    private sealed record DiskCreate(string Path) : Step;

    private sealed record DiskRename(string From, string To) : Step;

    private sealed record DiskDelete(string Path) : Step;

    private sealed record TabMove(EditorDocumentViewModel Document, string To) : Step;

    private sealed record TabClose(EditorDocumentViewModel Document) : Step;

    private sealed record DiskWrite(string Path, string Text, System.Text.Encoding? Encoding);

    private sealed class Plan
    {
        public List<Step> Steps { get; } = [];
        public List<DiskWrite> Writes { get; } = [];
        public List<(EditorDocumentViewModel Document, int Version)> Versions { get; } = [];
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Edição de workspace recusada: {Reason}")]
    private static partial void LogRejected(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha ao gravar edição de workspace em disco")]
    private static partial void LogDiskFailed(ILogger logger, Exception exception);
}