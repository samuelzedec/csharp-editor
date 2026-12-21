namespace Csharp.Editor.Core.Text;

/// <summary>
/// Posição num documento: linha e coluna a partir de zero, com a coluna em unidades UTF-16
/// (o mesmo que o LSP e o editor usam).
/// </summary>
public readonly record struct TextPosition : IComparable<TextPosition>
{
    public int Line { get; }
    public int Character { get; }

    public TextPosition(int line, int character)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(line);
        ArgumentOutOfRangeException.ThrowIfNegative(character);
        (Line, Character) = (line, character);
    }

    public int CompareTo(TextPosition other)
    {
        var byLine = Line.CompareTo(other.Line);
        return byLine != 0 ? byLine : Character.CompareTo(other.Character);
    }

    public static bool operator <(TextPosition left, TextPosition right) => left.CompareTo(right) < 0;
    public static bool operator >(TextPosition left, TextPosition right) => left.CompareTo(right) > 0;
    public static bool operator <=(TextPosition left, TextPosition right) => left.CompareTo(right) <= 0;
    public static bool operator >=(TextPosition left, TextPosition right) => left.CompareTo(right) >= 0;

    public override string ToString() => $"{Line + 1}:{Character + 1}";
}
