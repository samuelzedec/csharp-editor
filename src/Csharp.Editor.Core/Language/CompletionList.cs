namespace Csharp.Editor.Core.Language;

public sealed record CompletionList(IReadOnlyList<CompletionEntry> Items, bool IsIncomplete)
{
    public static readonly CompletionList Empty = new([], false);
}
