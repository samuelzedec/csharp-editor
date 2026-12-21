using Csharp.Editor.Core.Text;

namespace Csharp.Editor.Core.Editing;

/// <summary>Operação de uma edição de workspace, aplicada na ordem em que aparece.</summary>
public abstract record WorkspaceOperation;

/// <summary>
/// Edições de texto num arquivo. Os ranges se referem ao texto antes de qualquer uma delas (regra do
/// <c>WorkspaceEdit</c> do LSP). <see cref="ExpectedVersion"/> nulo = qualquer versão.
/// </summary>
public sealed record DocumentEdits(DocumentUri Uri, int? ExpectedVersion, IReadOnlyList<TextChange> Edits) : WorkspaceOperation;

public sealed record CreateFileOperation(DocumentUri Uri, bool Overwrite = false, bool IgnoreIfExists = false) : WorkspaceOperation;

public sealed record RenameFileOperation(DocumentUri OldUri, DocumentUri NewUri, bool Overwrite = false, bool IgnoreIfExists = false) : WorkspaceOperation;

public sealed record DeleteFileOperation(DocumentUri Uri, bool IgnoreIfNotExists = false) : WorkspaceOperation;

/// <summary>Edição de vários arquivos vinda do servidor (formatar, ações rápidas, rename).</summary>
public sealed record WorkspaceChange(IReadOnlyList<WorkspaceOperation> Operations)
{
    public static readonly WorkspaceChange Empty = new([]);

    public bool IsEmpty => Operations.Count == 0;
}