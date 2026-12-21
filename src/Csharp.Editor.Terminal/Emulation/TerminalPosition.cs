namespace Csharp.Editor.Terminal.Emulation;

/// <summary>Posição na grade inteira: <see cref="Line"/> absoluta (0 = linha mais antiga do histórico).</summary>
public readonly record struct TerminalPosition(int Line, int Column) : IComparable<TerminalPosition>
{
    public int CompareTo(TerminalPosition other) => Line != other.Line ? Line.CompareTo(other.Line) : Column.CompareTo(other.Column);

    public static bool operator <(TerminalPosition left, TerminalPosition right) => left.CompareTo(right) < 0;

    public static bool operator >(TerminalPosition left, TerminalPosition right) => left.CompareTo(right) > 0;

    public static bool operator <=(TerminalPosition left, TerminalPosition right) => left.CompareTo(right) <= 0;

    public static bool operator >=(TerminalPosition left, TerminalPosition right) => left.CompareTo(right) >= 0;
}