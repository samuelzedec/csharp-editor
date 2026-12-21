using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.Core.Editing;

/// <summary>Edição já convertida para deslocamentos no texto original.</summary>
public readonly record struct ResolvedEdit(int Offset, int Length, string Text);

/// <summary>
/// Edições simultâneas sobre o mesmo texto (todas relativas ao original). Não podem se sobrepor;
/// inserções na mesma posição saem na ordem da lista.
/// </summary>
public static class TextEdits
{
    public const string OverlappingCode = "text_edits.overlapping";

    /// <summary>Deslocamentos em ordem crescente (estável), validados contra sobreposição.</summary>
    public static Result<IReadOnlyList<ResolvedEdit>> Resolve(DocumentText text, IReadOnlyList<TextChange> edits)
    {
        var resolved = edits
            .Select((edit, index) =>
            {
                var start = text.ToOffset(edit.Range.Start);
                var end = Math.Max(start, text.ToOffset(edit.Range.End));
                return (Edit: new ResolvedEdit(start, end - start, edit.Text), Index: index);
            })
            .OrderBy(item => item.Edit.Offset)
            .ThenBy(item => item.Index)
            .Select(item => item.Edit)
            .ToList();

        for (var i = 1; i < resolved.Count; i++)
        {
            var previous = resolved[i - 1];
            if (previous.Offset + previous.Length > resolved[i].Offset)
                return Error.Validation($"Edições sobrepostas na posição {text.ToPosition(resolved[i].Offset)}.", OverlappingCode);
        }

        return resolved;
    }

    public static Result<string> Apply(DocumentText text, IReadOnlyList<TextChange> edits)
    {
        var resolved = Resolve(text, edits);
        if (resolved.IsFailure)
            return resolved.Error;

        var builder = new System.Text.StringBuilder(text.Content.Length);
        var cursor = 0;
        foreach (var edit in resolved.Value!)
        {
            builder.Append(text.Content, cursor, edit.Offset - cursor).Append(edit.Text);
            cursor = edit.Offset + edit.Length;
        }

        return builder.Append(text.Content, cursor, text.Content.Length - cursor).ToString();
    }
}