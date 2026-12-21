using System.Text;

namespace Csharp.Editor.Terminal.Emulation;

/// <summary>Uma linha da grade. <see cref="IsWrapped"/>: continua na linha seguinte (quebra automática).</summary>
public sealed class TerminalLine
{
    private TerminalCell[] _cells;

    internal TerminalLine(int columns, TerminalColor background = default)
    {
        _cells = new TerminalCell[columns];
        Clear(background);
    }

    public int Length => _cells.Length;

    public bool IsWrapped { get; internal set; }

    public TerminalCell this[int column]
    {
        get => _cells[column];
        internal set => _cells[column] = value;
    }

    public ReadOnlySpan<TerminalCell> Cells => _cells;

    internal Span<TerminalCell> WritableCells => _cells;

    internal void Clear(TerminalColor background = default)
    {
        _cells.AsSpan().Fill(TerminalCell.Blank(background));
        IsWrapped = false;
    }

    internal void Fill(int start, int end, TerminalCell cell)
    {
        start = Math.Clamp(start, 0, _cells.Length);
        end = Math.Clamp(end, start, _cells.Length);
        _cells.AsSpan(start, end - start).Fill(cell);
    }

    internal void Resize(int columns)
    {
        if (columns == _cells.Length)
            return;

        var old = _cells;
        _cells = new TerminalCell[columns];
        var keep = Math.Min(columns, old.Length);
        old.AsSpan(0, keep).CopyTo(_cells);
        _cells.AsSpan(keep).Fill(TerminalCell.Empty);
        if (keep > 0 && _cells[keep - 1].Width == 2)
            _cells[keep - 1] = TerminalCell.Empty;
    }

    internal void CopyFrom(TerminalLine other)
    {
        other._cells.AsSpan(0, Math.Min(other._cells.Length, _cells.Length)).CopyTo(_cells);
        IsWrapped = other.IsWrapped;
    }

    /// <summary>Texto da linha, sem os espaços em branco do fim.</summary>
    public string ToText()
    {
        var builder = new StringBuilder(_cells.Length);
        foreach (var cell in _cells)
            builder.Append(cell.Text);

        return builder.ToString().TrimEnd();
    }

    public override string ToString() => ToText();
}