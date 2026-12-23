using AvaloniaEdit.Document;

using Csharp.Editor.Core.Language;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>Aplica no documento do editor as edições que o servidor manda com a posição do cursor.</summary>
internal static class ServerEdits
{
    /// <summary>Troca o trecho da edição pelo texto (snippet expandido) e devolve onde o cursor fica.</summary>
    public static int Apply(TextDocument document, TextEditAtCaret edit)
    {
        var start = OffsetOf(document, edit.Range.Start);
        var end = Math.Max(start, OffsetOf(document, edit.Range.End));
        var (text, caret) = edit.Expand();
        document.Replace(start, end - start, text);
        return start + caret;
    }

    /// <summary>
    /// Edição de um item de completion já inserido em <c>[inserted, insertedEnd)</c>: o trecho trocado vai
    /// do início da edição (ou do item, o que vier antes) até o fim do que foi inserido, porque o texto que
    /// o servidor viu pode ter crescido enquanto se digitava com a lista aberta.
    /// </summary>
    public static int ApplyAccepted(TextDocument document, TextEditAtCaret edit, int inserted, int insertedEnd)
    {
        var rangeStart = Math.Min(OffsetOf(document, edit.Range.Start), insertedEnd);
        var start = Math.Min(rangeStart, inserted);
        var (text, caret) = edit.Expand();
        document.Replace(start, insertedEnd - start, text);
        return !edit.IsSnippet && edit.CaretOffset is { } offset
            ? Math.Clamp(offset + (start - rangeStart), 0, document.TextLength)
            : start + caret;
    }

    public static int OffsetOf(TextDocument document, TextPosition position)
    {
        var line = document.GetLineByNumber(Math.Clamp(position.Line + 1, 1, document.LineCount));
        return line.Offset + Math.Clamp(position.Character, 0, line.Length);
    }
}