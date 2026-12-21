namespace Csharp.Editor.Terminal.Emulation;

/// <summary>Estado salvo por DECSC (e pelo <c>?1049h</c>). DECAWM não entra: o xterm não o salva.</summary>
internal readonly record struct SavedCursor(
    int Row,
    int Column,
    bool PendingWrap,
    TerminalColor Foreground,
    TerminalColor Background,
    CellStyle Style,
    bool OriginMode,
    Charsets Charsets);

/// <summary>Conjuntos de caracteres G0/G1 e qual está em uso (SI/SO). Só ASCII e DEC Special Graphics.</summary>
internal readonly record struct Charsets(bool G0Graphics, bool G1Graphics, bool UseG1)
{
    public bool Graphics => UseG1 ? G1Graphics : G0Graphics;
}

/// <summary>
/// Uma tela (principal ou alternativa): linhas visíveis mais o histórico, cursor, região de rolagem
/// e tabulações. Linhas do histórico guardam a largura de quando saíram da tela; as visíveis são
/// ajustadas à largura atual ao serem acessadas.
/// </summary>
internal sealed class ScreenBuffer
{
    private readonly LineRing _lines;
    private readonly int _scrollback;
    private TerminalLine? _spare;

    public ScreenBuffer(int columns, int rows, int scrollback)
    {
        Columns = columns;
        Rows = rows;
        _scrollback = scrollback;
        _lines = new LineRing(rows + scrollback);
        for (var i = 0; i < rows; i++)
            _lines.Add(new TerminalLine(columns));

        ScrollBottom = rows - 1;
        TabStops = DefaultTabStops(columns);
    }

    public int Columns { get; private set; }

    public int Rows { get; private set; }

    public bool HasScrollback => _scrollback > 0;

    public int ScrollbackCount => _lines.Count - Rows;

    public int CursorRow { get; set; }

    public int CursorColumn { get; set; }

    public bool PendingWrap { get; set; }

    public SavedCursor? Saved { get; set; }

    public int ScrollTop { get; set; }

    public int ScrollBottom { get; set; }

    public bool[] TabStops { get; private set; }

    /// <summary>Linha visível (0 = topo da tela).</summary>
    public TerminalLine Row(int row)
    {
        var line = _lines[ScrollbackCount + row];
        if (line.Length != Columns)
            line.Resize(Columns);

        return line;
    }

    /// <summary>Linha pelo índice absoluto: 0 é a mais antiga do histórico.</summary>
    public TerminalLine Line(int index) => index >= ScrollbackCount ? Row(index - ScrollbackCount) : _lines[index];

    private void SetRow(int row, TerminalLine line) => _lines[ScrollbackCount + row] = line;

    /// <summary>Sobe a região de rolagem; com a região na tela inteira, a linha do topo vai para o histórico.</summary>
    public void ScrollUp(int count, TerminalColor background)
    {
        count = Math.Clamp(count, 0, ScrollBottom - ScrollTop + 1);
        for (var n = 0; n < count; n++)
        {
            if (HasScrollback && ScrollTop == 0 && ScrollBottom == Rows - 1)
            {
                var line = _spare ?? new TerminalLine(Columns);
                _spare = null;
                line.Resize(Columns);
                line.Clear(background);
                _spare = _lines.Add(line);
                continue;
            }

            var first = Row(ScrollTop);
            for (var row = ScrollTop; row < ScrollBottom; row++)
                SetRow(row, Row(row + 1));

            first.Clear(background);
            SetRow(ScrollBottom, first);
        }
    }

    /// <summary>Desce a região de rolagem (linha em branco entra no topo da região).</summary>
    public void ScrollDown(int count, TerminalColor background)
    {
        count = Math.Clamp(count, 0, ScrollBottom - ScrollTop + 1);
        for (var n = 0; n < count; n++)
        {
            var last = Row(ScrollBottom);
            for (var row = ScrollBottom; row > ScrollTop; row--)
                SetRow(row, Row(row - 1));

            last.Clear(background);
            SetRow(ScrollTop, last);
        }
    }

    /// <summary>Insere <paramref name="count"/> linhas em branco na linha do cursor (dentro da região).</summary>
    public void InsertLines(int count, TerminalColor background)
    {
        if (CursorRow < ScrollTop || CursorRow > ScrollBottom)
            return;

        var top = ScrollTop;
        ScrollTop = CursorRow;
        ScrollDown(count, background);
        ScrollTop = top;
    }

    public void DeleteLines(int count, TerminalColor background)
    {
        if (CursorRow < ScrollTop || CursorRow > ScrollBottom)
            return;

        var top = ScrollTop;
        ScrollTop = CursorRow;
        RegionScrollUp(count, background);
        ScrollTop = top;
    }

    /// <summary>Sobe só a região, sem mandar nada para o histórico (DL e SU com região parcial).</summary>
    public void RegionScrollUp(int count, TerminalColor background)
    {
        count = Math.Clamp(count, 0, ScrollBottom - ScrollTop + 1);
        for (var n = 0; n < count; n++)
        {
            var first = Row(ScrollTop);
            for (var row = ScrollTop; row < ScrollBottom; row++)
                SetRow(row, Row(row + 1));

            first.Clear(background);
            SetRow(ScrollBottom, first);
        }
    }

    /// <summary>Apaga tudo (linhas visíveis e histórico).</summary>
    public void Reset()
    {
        _lines.Clear();
        for (var i = 0; i < Rows; i++)
            _lines.Add(new TerminalLine(Columns));

        CursorRow = 0;
        CursorColumn = 0;
        PendingWrap = false;
        ScrollTop = 0;
        ScrollBottom = Rows - 1;
        Saved = null;
        TabStops = DefaultTabStops(Columns);
    }

    public void ClearScrollback()
    {
        var visible = new TerminalLine[Rows];
        for (var i = 0; i < Rows; i++)
            visible[i] = Row(i);

        _lines.Clear();
        foreach (var line in visible)
            _lines.Add(line);
    }

    /// <summary>
    /// Novo tamanho, sem reflow. Mais linhas: puxa do histórico (o conteúdo desce junto com o cursor).
    /// Menos linhas: tira primeiro as linhas abaixo do cursor, depois manda o topo para o histórico.
    /// </summary>
    public void Resize(int columns, int rows)
    {
        if (rows > Rows)
        {
            _lines.Resize(Math.Max(_lines.Capacity, rows + _scrollback));
            var pulled = Math.Min(rows - Rows, ScrollbackCount);
            for (var i = 0; i < rows - Rows - pulled; i++)
                _lines.Add(new TerminalLine(columns));

            CursorRow += pulled;
        }
        else if (rows < Rows)
        {
            var excess = Rows - rows;
            var below = Math.Min(excess, Rows - 1 - CursorRow);
            for (var i = 0; i < below; i++)
                _lines.RemoveLast();

            CursorRow -= excess - below;
        }

        Rows = rows;
        Columns = columns;
        _lines.Resize(rows + _scrollback);
        while (_lines.Count < rows)
            _lines.Add(new TerminalLine(columns));

        var tabs = DefaultTabStops(columns);
        Array.Copy(TabStops, tabs, Math.Min(TabStops.Length, tabs.Length));
        TabStops = tabs;
        ScrollTop = 0;
        ScrollBottom = rows - 1;
        CursorRow = Math.Clamp(CursorRow, 0, rows - 1);
        CursorColumn = Math.Clamp(CursorColumn, 0, columns - 1);
        PendingWrap = false;
        if (Saved is { } saved)
            Saved = saved with { Row = Math.Clamp(saved.Row, 0, rows - 1), Column = Math.Clamp(saved.Column, 0, columns - 1) };
    }

    private static bool[] DefaultTabStops(int columns)
    {
        var stops = new bool[columns];
        for (var i = 8; i < columns; i += 8)
            stops[i] = true;

        return stops;
    }
}