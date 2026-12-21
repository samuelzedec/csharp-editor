namespace Csharp.Editor.Core.Language;

/// <summary>
/// Item de completion independente do LSP. <see cref="ResolveHandle"/> é opaco para a UI: só a camada
/// de protocolo sabe usá-lo para pedir detalhes.
/// </summary>
public sealed record CompletionEntry(
    string Label,
    CompletionKind Kind,
    string? Detail = null,
    string? Documentation = null,
    string? InsertText = null,
    string? FilterText = null,
    string? SortText = null,
    object? ResolveHandle = null)
{
    public string EffectiveInsertText => InsertText ?? Label;
    public string EffectiveFilterText => FilterText ?? Label;
    public string EffectiveSortText => SortText ?? Label;
}
