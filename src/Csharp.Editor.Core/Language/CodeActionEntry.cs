using Csharp.Editor.Core.Editing;

namespace Csharp.Editor.Core.Language;

public enum CodeActionCategory
{
    QuickFix,
    Refactoring,
    Other,
}

/// <summary>
/// Ação rápida independente do LSP. Sem <see cref="Edit"/>, a edição vem sob demanda pelo
/// <see cref="ResolveHandle"/> (opaco para a UI). Com <see cref="Children"/>, é um grupo (submenu).
/// <see cref="DisabledReason"/> preenchido = aparece, mas não pode ser aplicada.
/// </summary>
public sealed record CodeActionEntry(
    string Title,
    CodeActionCategory Category,
    bool IsPreferred = false,
    WorkspaceChange? Edit = null,
    object? ResolveHandle = null,
    IReadOnlyList<CodeActionEntry>? Children = null,
    string? DisabledReason = null)
{
    public bool IsGroup => Children is { Count: > 0 };

    public bool IsEnabled => DisabledReason is null;
}

/// <summary>Ordem do menu de ações rápidas: correções primeiro (preferidas no topo), depois refatorações.</summary>
public static class CodeActionOrdering
{
    public static IReadOnlyList<CodeActionEntry> Sort(IEnumerable<CodeActionEntry> actions) =>
        [.. actions
            .Select((action, index) => (Action: action, Index: index))
            .OrderBy(item => item.Action.Category)
            .ThenBy(item => item.Action.IsPreferred ? 0 : 1)
            .ThenBy(item => item.Index)
            .Select(item => item.Action)];
}