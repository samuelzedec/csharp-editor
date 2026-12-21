namespace Csharp.Editor.Core.Text;

/// <summary>
/// Texto imutável de um documento com aplicação de mudanças incrementais por posição (linha e coluna
/// UTF-16, como no LSP). Linhas terminam em <c>\n</c>, <c>\r\n</c> ou <c>\r</c>.
/// </summary>
public sealed class DocumentText
{
    private readonly int[] _lineStarts;

    public DocumentText(string content)
    {
        Content = content;
        _lineStarts = ComputeLineStarts(content);
    }

    public string Content { get; }

    public int LineCount => _lineStarts.Length;

    /// <summary>Deslocamento de <paramref name="position"/>; coluna além do fim da linha é limitada ao fim da linha.</summary>
    public int ToOffset(TextPosition position)
    {
        if (position.Line >= _lineStarts.Length)
            return Content.Length;

        var start = _lineStarts[position.Line];
        var end = position.Line + 1 < _lineStarts.Length ? _lineStarts[position.Line + 1] : Content.Length;
        var contentEnd = end;
        while (contentEnd > start && Content[contentEnd - 1] is '\n' or '\r')
            contentEnd--;

        return Math.Min(start + position.Character, contentEnd);
    }

    public TextPosition ToPosition(int offset)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, Content.Length);
        var line = Array.BinarySearch(_lineStarts, offset);
        if (line < 0)
            line = ~line - 1;

        return new TextPosition(line, offset - _lineStarts[line]);
    }

    public DocumentText Apply(TextChange change)
    {
        var start = ToOffset(change.Range.Start);
        var end = Math.Max(start, ToOffset(change.Range.End));
        return new DocumentText(string.Concat(Content.AsSpan(0, start), change.Text, Content.AsSpan(end)));
    }

    /// <summary>Aplica as mudanças em sequência; cada uma é relativa ao texto já com as anteriores aplicadas (regra do LSP).</summary>
    public DocumentText Apply(IEnumerable<TextChange> changes) => changes.Aggregate(this, static (text, change) => text.Apply(change));

    private static int[] ComputeLineStarts(string content)
    {
        var starts = new List<int> { 0 };
        for (var i = 0; i < content.Length; i++)
        {
            if (content[i] == '\r')
            {
                if (i + 1 < content.Length && content[i + 1] == '\n')
                    i++;
                starts.Add(i + 1);
            }
            else if (content[i] == '\n')
            {
                starts.Add(i + 1);
            }
        }

        return [.. starts];
    }
}