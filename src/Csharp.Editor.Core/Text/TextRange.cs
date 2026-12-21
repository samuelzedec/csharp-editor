namespace Csharp.Editor.Core.Text;

/// <summary>
/// Intervalo semiaberto [<see cref="Start"/>, <see cref="End"/>) num documento.
/// </summary>
public readonly record struct TextRange
{
    public TextPosition Start { get; }
    public TextPosition End { get; }

    public TextRange(TextPosition start, TextPosition end)
    {
        if (end < start)
            throw new ArgumentException($"O fim ({end}) vem antes do início ({start}).", nameof(end));

        (Start, End) = (start, end);
    }

    public bool IsEmpty => Start == End;

    public bool Contains(TextPosition position) =>
        IsEmpty ? position == Start : position >= Start && position < End;

    public override string ToString() => $"{Start}-{End}";
}
