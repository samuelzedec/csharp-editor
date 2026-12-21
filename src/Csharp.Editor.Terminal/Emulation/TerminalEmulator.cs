using System.Text;

namespace Csharp.Editor.Terminal.Emulation;

/// <summary>Rastreamento de mouse pedido pelo programa (<c>?1000</c>, <c>?1002</c>, <c>?1003</c>).</summary>
public enum MouseTracking
{
    None,
    Click,
    Drag,
    Any,
}

/// <summary>
/// Emulador VT/xterm sem UI (ADR-0014): recebe os bytes do PTY e mantém a grade, o cursor e os modos.
/// Não é thread-safe: o host serializa <see cref="Feed"/>, <see cref="Resize"/> e as leituras.
/// Respostas devidas ao programa (DSR, DA) saem por <see cref="Reply"/>.
/// </summary>
public sealed class TerminalEmulator : IVtHandler
{
    private const int DefaultScrollback = 10_000;

    private static readonly char[] DecGraphics =
        "◆▒␉␌␍␊°±␤␋┘┐┌└┼⎺⎻─⎼⎽├┤┴┬│≤≥π≠£·".ToCharArray();

    private readonly VtParser _parser;
    private readonly ScreenBuffer _normal;
    private readonly ScreenBuffer _alternate;
    private ScreenBuffer _screen;
    private TerminalColor _foreground;
    private TerminalColor _background;
    private CellStyle _style;
    private Charsets _charsets;
    private bool _originMode;
    private bool _insertMode;
    private bool _newLineMode;
    private int _lastRune = ' ';
    private int _utf8Needed;
    private int _utf8CodePoint;
    private int _utf8Min;

    public TerminalEmulator(int columns, int rows, int scrollback = DefaultScrollback)
    {
        columns = Math.Max(2, columns);
        rows = Math.Max(1, rows);
        _normal = new ScreenBuffer(columns, rows, scrollback);
        _alternate = new ScreenBuffer(columns, rows, 0);
        _screen = _normal;
        _parser = new VtParser(this);
    }

    public int Columns => _screen.Columns;

    public int Rows => _screen.Rows;

    public int CursorRow => _screen.CursorRow;

    public int CursorColumn => _screen.CursorColumn;

    public bool CursorVisible { get; private set; } = true;

    public bool IsAlternateScreen => _screen == _alternate;

    public bool AutoWrap { get; private set; } = true;

    public bool ApplicationCursorKeys { get; private set; }

    public bool ApplicationKeypad { get; private set; }

    public bool BracketedPaste { get; private set; }

    public MouseTracking MouseTracking { get; private set; }

    public bool SgrMouse { get; private set; }

    public string Title { get; private set; } = string.Empty;

    /// <summary>Linhas no histórico (0 na tela alternativa).</summary>
    public int ScrollbackCount => _screen.ScrollbackCount;

    /// <summary>Aumenta a cada mudança na tela; o renderizador redesenha quando muda.</summary>
    public long Version { get; private set; }

    /// <summary>Bytes que o programa deve receber (respostas a DSR/DA).</summary>
    public event Action<byte[]>? Reply;

    public event Action? Bell;

    public event Action<string>? TitleChanged;

    /// <summary>Linha visível (0 = topo).</summary>
    public TerminalLine GetViewportLine(int row) => _screen.Row(row);

    /// <summary>Linha pelo índice absoluto: 0 é a mais antiga do histórico; <see cref="ScrollbackCount"/> é o topo da tela.</summary>
    public TerminalLine GetLine(int index) => _screen.Line(index);

    /// <summary>Texto das linhas visíveis, sem espaços no fim de cada linha nem linhas vazias no fim.</summary>
    public string GetScreenText()
    {
        var lines = new string[Rows];
        for (var row = 0; row < Rows; row++)
            lines[row] = _screen.Row(row).ToText();

        return string.Join('\n', lines).TrimEnd('\n');
    }

    /// <summary>Total de linhas (histórico + tela).</summary>
    public int LineCount => ScrollbackCount + Rows;

    /// <summary>A linha lógica que contém a linha <paramref name="index"/>, juntando as quebras automáticas.</summary>
    public TerminalLogicalLine GetLogicalLine(int index)
    {
        var first = Math.Clamp(index, 0, LineCount - 1);
        while (first > 0 && GetLine(first - 1).IsWrapped)
            first--;

        var text = new StringBuilder();
        var positions = new List<TerminalPosition>();
        for (var lineIndex = first; lineIndex < LineCount; lineIndex++)
        {
            var line = GetLine(lineIndex);
            for (var column = 0; column < line.Length; column++)
            {
                var cell = line[column];
                if (cell.IsContinuation)
                    continue;

                foreach (var character in cell.Text)
                {
                    text.Append(character);
                    positions.Add(new TerminalPosition(lineIndex, column));
                }
            }

            if (!line.IsWrapped)
                break;
        }

        return new TerminalLogicalLine(text.ToString(), positions);
    }

    /// <summary>
    /// Texto entre duas posições, as duas inclusive (a ordem não importa). Linhas quebradas pela
    /// largura voltam unidas; as demais, separadas por <c>\n</c>, sem os espaços do fim.
    /// </summary>
    public string GetText(TerminalPosition start, TerminalPosition end)
    {
        if (start > end)
            (start, end) = (end, start);

        var first = Math.Clamp(start.Line, 0, LineCount - 1);
        var last = Math.Clamp(end.Line, 0, LineCount - 1);
        var builder = new StringBuilder();
        for (var index = first; index <= last; index++)
        {
            var line = GetLine(index);
            var from = index == start.Line ? Math.Clamp(start.Column, 0, line.Length) : 0;
            var to = index == end.Line ? Math.Clamp(end.Column + 1, 0, line.Length) : line.Length;
            var text = new StringBuilder();
            for (var column = from; column < to; column++)
                text.Append(line[column].Text);

            var wrapped = line.IsWrapped && index < last && to == line.Length;
            builder.Append(wrapped ? text.ToString() : text.ToString().TrimEnd());
            if (index < last && !wrapped)
                builder.Append('\n');
        }

        return builder.ToString();
    }

    public void Feed(ReadOnlySpan<byte> data)
    {
        foreach (var value in data)
        {
            if (_utf8Needed > 0)
            {
                if ((value & 0xC0) == 0x80)
                {
                    _utf8CodePoint = (_utf8CodePoint << 6) | (value & 0x3F);
                    if (--_utf8Needed == 0)
                        _parser.Advance(_utf8CodePoint < _utf8Min || _utf8CodePoint is > 0x10FFFF or (>= 0xD800 and <= 0xDFFF) ? 0xFFFD : _utf8CodePoint);

                    continue;
                }

                _utf8Needed = 0;
                _parser.Advance(0xFFFD);
            }

            if (value < 0x80)
            {
                _parser.Advance(value);
            }
            else if ((value & 0xE0) == 0xC0)
            {
                (_utf8Needed, _utf8CodePoint, _utf8Min) = (1, value & 0x1F, 0x80);
            }
            else if ((value & 0xF0) == 0xE0)
            {
                (_utf8Needed, _utf8CodePoint, _utf8Min) = (2, value & 0x0F, 0x800);
            }
            else if ((value & 0xF8) == 0xF0)
            {
                (_utf8Needed, _utf8CodePoint, _utf8Min) = (3, value & 0x07, 0x10000);
            }
            else
            {
                _parser.Advance(0xFFFD);
            }
        }

        Version++;
    }

    public void Feed(string text) => Feed(Encoding.UTF8.GetBytes(text));

    public void Resize(int columns, int rows)
    {
        columns = Math.Max(2, columns);
        rows = Math.Max(1, rows);
        if (columns == Columns && rows == Rows)
            return;

        _normal.Resize(columns, rows);
        _alternate.Resize(columns, rows);
        Version++;
    }

    // ---- IVtHandler ----

    void IVtHandler.Print(int rune)
    {
        if (_charsets.Graphics && rune is >= 0x60 and <= 0x7E)
            rune = DecGraphics[rune - 0x60];

        var width = CharWidth.Of(rune);
        var screen = _screen;
        if (width == 0)
        {
            AppendCombining(rune);
            return;
        }

        _lastRune = rune;
        if (screen.PendingWrap)
        {
            if (AutoWrap)
            {
                screen.Row(screen.CursorRow).IsWrapped = true;
                screen.CursorColumn = 0;
                Index();
            }

            screen.PendingWrap = false;
        }

        if (width == 2 && screen.CursorColumn == screen.Columns - 1)
        {
            if (!AutoWrap)
                return;

            screen.Row(screen.CursorRow)[screen.CursorColumn] = TerminalCell.Blank(_background);
            screen.Row(screen.CursorRow).IsWrapped = true;
            screen.CursorColumn = 0;
            Index();
        }

        var line = screen.Row(screen.CursorRow);
        var column = screen.CursorColumn;
        if (_insertMode)
            ShiftRight(line, column, width);

        ClearWideAt(line, column);
        if (width == 2)
            ClearWideAt(line, column + 1);

        line[column] = new TerminalCell(rune, (byte)width, _foreground, _background, _style);
        if (width == 2)
            line[column + 1] = new TerminalCell(0, 0, _foreground, _background, _style);

        if (column + width >= screen.Columns)
        {
            screen.CursorColumn = screen.Columns - 1;
            screen.PendingWrap = true;
        }
        else
        {
            screen.CursorColumn = column + width;
        }
    }

    void IVtHandler.Execute(int control)
    {
        var screen = _screen;
        switch (control)
        {
            case 0x07:
                Bell?.Invoke();
                break;
            case 0x08:
                screen.PendingWrap = false;
                if (screen.CursorColumn > 0)
                    screen.CursorColumn--;

                break;
            case 0x09:
                TabForward(1);
                break;
            case 0x0A or 0x0B or 0x0C:
                Index();
                if (_newLineMode)
                    screen.CursorColumn = 0;

                break;
            case 0x0D:
                screen.CursorColumn = 0;
                screen.PendingWrap = false;
                break;
            case 0x0E:
                _charsets = _charsets with { UseG1 = true };
                break;
            case 0x0F:
                _charsets = _charsets with { UseG1 = false };
                break;
        }
    }

    void IVtHandler.EscDispatch(ReadOnlySpan<char> intermediates, char final)
    {
        if (intermediates.Length == 1 && intermediates[0] is '(' or ')')
        {
            var graphics = final == '0';
            _charsets = intermediates[0] == '(' ? _charsets with { G0Graphics = graphics } : _charsets with { G1Graphics = graphics };
            return;
        }

        if (intermediates.Length > 0)
            return;

        switch (final)
        {
            case '7':
                SaveCursor();
                break;
            case '8':
                RestoreCursor();
                break;
            case 'D':
                Index();
                break;
            case 'E':
                _screen.CursorColumn = 0;
                Index();
                break;
            case 'M':
                ReverseIndex();
                break;
            case 'H':
                _screen.TabStops[_screen.CursorColumn] = true;
                break;
            case '=':
                ApplicationKeypad = true;
                break;
            case '>':
                ApplicationKeypad = false;
                break;
            case 'c':
                FullReset();
                break;
        }
    }

    void IVtHandler.OscDispatch(string data)
    {
        var separator = data.IndexOf(';', StringComparison.Ordinal);
        if (separator <= 0)
            return;

        if (data.AsSpan(0, separator) is "0" or "2")
        {
            Title = data[(separator + 1)..];
            TitleChanged?.Invoke(Title);
        }
    }

    void IVtHandler.CsiDispatch(VtParameters p, char privateMarker, ReadOnlySpan<char> intermediates, char final)
    {
        var screen = _screen;
        if (privateMarker == '?')
        {
            if (final is 'h' or 'l')
                SetPrivateModes(p, final == 'h');

            return;
        }

        if (privateMarker == '>')
        {
            if (final == 'c')
                Send("\x1b[>0;10;1c");

            return;
        }

        if (privateMarker != '\0')
            return;

        if (intermediates.Length > 0)
        {
            if (intermediates is "!" && final == 'p')
                SoftReset();

            return;
        }

        switch (final)
        {
            case '@':
                InsertCharacters(p.Get(0, 1));
                break;
            case 'A':
                MoveCursor(screen.CursorRow - p.Get(0, 1), screen.CursorColumn, clampToRegion: true);
                break;
            case 'B' or 'e':
                MoveCursor(screen.CursorRow + p.Get(0, 1), screen.CursorColumn, clampToRegion: true);
                break;
            case 'C' or 'a':
                MoveCursor(screen.CursorRow, screen.CursorColumn + p.Get(0, 1), clampToRegion: true);
                break;
            case 'D':
                MoveCursor(screen.CursorRow, screen.CursorColumn - p.Get(0, 1), clampToRegion: true);
                break;
            case 'E':
                MoveCursor(screen.CursorRow + p.Get(0, 1), 0, clampToRegion: true);
                break;
            case 'F':
                MoveCursor(screen.CursorRow - p.Get(0, 1), 0, clampToRegion: true);
                break;
            case 'G' or '`':
                MoveCursor(screen.CursorRow, p.Get(0, 1) - 1, clampToRegion: true);
                break;
            case 'H' or 'f':
                SetCursorPosition(p.Get(0, 1) - 1, p.Get(1, 1) - 1);
                break;
            case 'I':
                TabForward(p.Get(0, 1));
                break;
            case 'J':
                EraseInDisplay(Math.Max(0, p[0]));
                break;
            case 'K':
                EraseInLine(Math.Max(0, p[0]));
                break;
            case 'L':
                screen.InsertLines(p.Get(0, 1), _background);
                screen.CursorColumn = 0;
                screen.PendingWrap = false;
                break;
            case 'M':
                screen.DeleteLines(p.Get(0, 1), _background);
                screen.CursorColumn = 0;
                screen.PendingWrap = false;
                break;
            case 'P':
                DeleteCharacters(p.Get(0, 1));
                break;
            case 'S':
                screen.RegionScrollUp(p.Get(0, 1), _background);
                break;
            case 'T':
                screen.ScrollDown(p.Get(0, 1), _background);
                break;
            case 'X':
                EraseCharacters(p.Get(0, 1));
                break;
            case 'Z':
                TabBackward(p.Get(0, 1));
                break;
            case 'b':
                for (var i = Math.Min(p.Get(0, 1), 65535); i > 0; i--)
                    ((IVtHandler)this).Print(_lastRune);

                break;
            case 'c':
                if (p[0] <= 0)
                    Send("\x1b[?62;22c");

                break;
            case 'd':
                MoveCursor(p.Get(0, 1) - 1 + (_originMode ? screen.ScrollTop : 0), screen.CursorColumn, clampToRegion: _originMode);
                break;
            case 'g':
                if (p[0] <= 0)
                    screen.TabStops[screen.CursorColumn] = false;
                else if (p[0] == 3)
                    Array.Clear(screen.TabStops);

                break;
            case 'h' or 'l':
                SetAnsiModes(p, final == 'h');
                break;
            case 'm':
                SelectGraphicRendition(p);
                break;
            case 'n':
                DeviceStatusReport(p[0]);
                break;
            case 'r':
                SetScrollRegion(p.Get(0, 1) - 1, p.Get(1, screen.Rows) - 1);
                break;
            case 's':
                SaveCursor();
                break;
            case 'u':
                RestoreCursor();
                break;
        }
    }

    // ---- cursor e rolagem ----

    private void Index()
    {
        var screen = _screen;
        screen.PendingWrap = false;
        if (screen.CursorRow == screen.ScrollBottom)
            screen.ScrollUp(1, _background);
        else if (screen.CursorRow < screen.Rows - 1)
            screen.CursorRow++;
    }

    private void ReverseIndex()
    {
        var screen = _screen;
        screen.PendingWrap = false;
        if (screen.CursorRow == screen.ScrollTop)
            screen.ScrollDown(1, _background);
        else if (screen.CursorRow > 0)
            screen.CursorRow--;
    }

    private void MoveCursor(int row, int column, bool clampToRegion)
    {
        var screen = _screen;
        var (top, bottom) = clampToRegion && screen.CursorRow >= screen.ScrollTop && screen.CursorRow <= screen.ScrollBottom
            ? (screen.ScrollTop, screen.ScrollBottom)
            : (0, screen.Rows - 1);
        screen.CursorRow = Math.Clamp(row, top, bottom);
        screen.CursorColumn = Math.Clamp(column, 0, screen.Columns - 1);
        screen.PendingWrap = false;
    }

    private void SetCursorPosition(int row, int column)
    {
        var screen = _screen;
        if (_originMode)
        {
            screen.CursorRow = Math.Clamp(row + screen.ScrollTop, screen.ScrollTop, screen.ScrollBottom);
        }
        else
        {
            screen.CursorRow = Math.Clamp(row, 0, screen.Rows - 1);
        }

        screen.CursorColumn = Math.Clamp(column, 0, screen.Columns - 1);
        screen.PendingWrap = false;
    }

    private void SetScrollRegion(int top, int bottom)
    {
        var screen = _screen;
        bottom = Math.Min(bottom, screen.Rows - 1);
        if (top < 0 || top >= bottom)
            return;

        screen.ScrollTop = top;
        screen.ScrollBottom = bottom;
        SetCursorPosition(0, 0);
    }

    private void TabForward(int count)
    {
        var screen = _screen;
        screen.PendingWrap = false;
        for (var n = 0; n < count && screen.CursorColumn < screen.Columns - 1; n++)
        {
            do
            {
                screen.CursorColumn++;
            }
            while (screen.CursorColumn < screen.Columns - 1 && !screen.TabStops[screen.CursorColumn]);
        }
    }

    private void TabBackward(int count)
    {
        var screen = _screen;
        screen.PendingWrap = false;
        for (var n = 0; n < count && screen.CursorColumn > 0; n++)
        {
            do
            {
                screen.CursorColumn--;
            }
            while (screen.CursorColumn > 0 && !screen.TabStops[screen.CursorColumn]);
        }
    }

    private void SaveCursor() =>
        _screen.Saved = new SavedCursor(_screen.CursorRow, _screen.CursorColumn, _screen.PendingWrap, _foreground, _background, _style, _originMode, _charsets);

    private void RestoreCursor()
    {
        var screen = _screen;
        if (screen.Saved is not { } saved)
        {
            SetCursorPosition(0, 0);
            return;
        }

        screen.CursorRow = Math.Clamp(saved.Row, 0, screen.Rows - 1);
        screen.CursorColumn = Math.Clamp(saved.Column, 0, screen.Columns - 1);
        screen.PendingWrap = saved.PendingWrap;
        (_foreground, _background, _style, _originMode, _charsets) = (saved.Foreground, saved.Background, saved.Style, saved.OriginMode, saved.Charsets);
    }

    // ---- apagar, inserir, remover ----

    private void EraseInDisplay(int mode)
    {
        var screen = _screen;
        var blank = TerminalCell.Blank(_background);
        switch (mode)
        {
            case 0:
                EraseInLine(0);
                for (var row = screen.CursorRow + 1; row < screen.Rows; row++)
                    screen.Row(row).Clear(_background);

                break;
            case 1:
                for (var row = 0; row < screen.CursorRow; row++)
                    screen.Row(row).Clear(_background);

                screen.Row(screen.CursorRow).Fill(0, screen.CursorColumn + 1, blank);
                break;
            case 2:
                for (var row = 0; row < screen.Rows; row++)
                    screen.Row(row).Clear(_background);

                break;
            case 3:
                screen.ClearScrollback();
                break;
        }
    }

    private void EraseInLine(int mode)
    {
        var screen = _screen;
        var line = screen.Row(screen.CursorRow);
        var blank = TerminalCell.Blank(_background);
        switch (mode)
        {
            case 0:
                ClearWideAt(line, screen.CursorColumn);
                line.Fill(screen.CursorColumn, screen.Columns, blank);
                line.IsWrapped = false;
                break;
            case 1:
                ClearWideAt(line, screen.CursorColumn);
                line.Fill(0, screen.CursorColumn + 1, blank);
                break;
            case 2:
                line.Fill(0, screen.Columns, blank);
                line.IsWrapped = false;
                break;
        }
    }

    private void EraseCharacters(int count)
    {
        var screen = _screen;
        var line = screen.Row(screen.CursorRow);
        ClearWideAt(line, screen.CursorColumn);
        line.Fill(screen.CursorColumn, screen.CursorColumn + count, TerminalCell.Blank(_background));
        screen.PendingWrap = false;
    }

    private void InsertCharacters(int count)
    {
        var screen = _screen;
        ShiftRight(screen.Row(screen.CursorRow), screen.CursorColumn, count);
        screen.PendingWrap = false;
    }

    private void ShiftRight(TerminalLine line, int column, int count)
    {
        var cells = line.WritableCells;
        count = Math.Min(count, cells.Length - column);
        if (count <= 0)
            return;

        cells[column..(cells.Length - count)].CopyTo(cells[(column + count)..]);
        cells.Slice(column, count).Fill(TerminalCell.Blank(_background));
    }

    private void DeleteCharacters(int count)
    {
        var screen = _screen;
        var cells = screen.Row(screen.CursorRow).WritableCells;
        var column = screen.CursorColumn;
        count = Math.Min(count, cells.Length - column);
        cells[(column + count)..].CopyTo(cells[column..]);
        cells[(cells.Length - count)..].Fill(TerminalCell.Blank(_background));
        screen.PendingWrap = false;
    }

    /// <summary>Sobrescrever metade de um caractere largo apaga a outra metade.</summary>
    private static void ClearWideAt(TerminalLine line, int column)
    {
        if (column < 0 || column >= line.Length)
            return;

        var cell = line[column];
        if (cell.Width == 0 && column > 0 && line[column - 1].Width == 2)
            line[column - 1] = line[column - 1] with { Rune = 0, Width = 1 };
        else if (cell.Width == 2 && column + 1 < line.Length)
            line[column + 1] = line[column + 1] with { Rune = 0, Width = 1 };
    }

    private void AppendCombining(int rune)
    {
        var screen = _screen;
        var line = screen.Row(screen.CursorRow);
        var column = screen.PendingWrap ? screen.CursorColumn : screen.CursorColumn - 1;
        if (column >= 0 && line[column].Width == 0 && column > 0)
            column--;

        if (column < 0 || line[column].Rune == 0)
            return;

        var cell = line[column];
        line[column] = cell with { Combining = cell.Combining + char.ConvertFromUtf32(rune) };
    }

    // ---- modos ----

    private void SetPrivateModes(VtParameters p, bool enable)
    {
        for (var i = 0; i < p.Count; i++)
        {
            switch (p[i])
            {
                case 1:
                    ApplicationCursorKeys = enable;
                    break;
                case 6:
                    _originMode = enable;
                    SetCursorPosition(0, 0);
                    break;
                case 7:
                    AutoWrap = enable;
                    break;
                case 25:
                    CursorVisible = enable;
                    break;
                case 47 or 1047:
                    SwitchScreen(enable, clearOnEnter: p[i] == 1047, saveCursor: false);
                    break;
                case 1048:
                    if (enable)
                        SaveCursor();
                    else
                        RestoreCursor();

                    break;
                case 1049:
                    SwitchScreen(enable, clearOnEnter: true, saveCursor: true);
                    break;
                case 1000:
                    MouseTracking = enable ? MouseTracking.Click : MouseTracking.None;
                    break;
                case 1002:
                    MouseTracking = enable ? MouseTracking.Drag : MouseTracking.None;
                    break;
                case 1003:
                    MouseTracking = enable ? MouseTracking.Any : MouseTracking.None;
                    break;
                case 1006:
                    SgrMouse = enable;
                    break;
                case 2004:
                    BracketedPaste = enable;
                    break;
            }
        }
    }

    private void SetAnsiModes(VtParameters p, bool enable)
    {
        for (var i = 0; i < p.Count; i++)
        {
            if (p[i] == 4)
                _insertMode = enable;
            else if (p[i] == 20)
                _newLineMode = enable;
        }
    }

    private void SwitchScreen(bool alternate, bool clearOnEnter, bool saveCursor)
    {
        if (alternate == IsAlternateScreen)
            return;

        if (alternate)
        {
            if (saveCursor)
                SaveCursor();

            var (row, column) = (_normal.CursorRow, _normal.CursorColumn);
            _screen = _alternate;
            if (clearOnEnter)
                _alternate.Reset();

            (_alternate.CursorRow, _alternate.CursorColumn) = (row, column);
        }
        else
        {
            var (row, column) = (_alternate.CursorRow, _alternate.CursorColumn);
            _screen = _normal;
            if (saveCursor)
            {
                RestoreCursor();
            }
            else
            {
                (_normal.CursorRow, _normal.CursorColumn) = (row, column);
            }
        }
    }

    private void SoftReset()
    {
        CursorVisible = true;
        _originMode = false;
        AutoWrap = true;
        _insertMode = false;
        ApplicationCursorKeys = false;
        ApplicationKeypad = false;
        (_foreground, _background, _style) = (default, default, CellStyle.None);
        _charsets = default;
        _screen.ScrollTop = 0;
        _screen.ScrollBottom = _screen.Rows - 1;
        _screen.Saved = null;
    }

    private void FullReset()
    {
        SoftReset();
        _screen = _normal;
        _normal.Reset();
        _alternate.Reset();
        BracketedPaste = false;
        MouseTracking = MouseTracking.None;
        SgrMouse = false;
        _newLineMode = false;
        Title = string.Empty;
    }

    // ---- SGR ----

    private void SelectGraphicRendition(VtParameters p)
    {
        if (p.Count == 0)
        {
            (_foreground, _background, _style) = (default, default, CellStyle.None);
            return;
        }

        for (var i = 0; i < p.Count; i++)
        {
            var code = Math.Max(0, p[i]);
            switch (code)
            {
                case 0:
                    (_foreground, _background, _style) = (default, default, CellStyle.None);
                    break;
                case 1:
                    _style |= CellStyle.Bold;
                    break;
                case 2:
                    _style |= CellStyle.Faint;
                    break;
                case 3:
                    _style |= CellStyle.Italic;
                    break;
                case 4:
                    if (i + 1 < p.Count && p.IsSub(i + 1))
                    {
                        _style = p[i + 1] == 0 ? _style & ~CellStyle.Underline : _style | CellStyle.Underline;
                        i++;
                    }
                    else
                    {
                        _style |= CellStyle.Underline;
                    }

                    break;
                case 5 or 6:
                    _style |= CellStyle.Blink;
                    break;
                case 7:
                    _style |= CellStyle.Inverse;
                    break;
                case 8:
                    _style |= CellStyle.Hidden;
                    break;
                case 9:
                    _style |= CellStyle.Strikethrough;
                    break;
                case 21:
                    _style |= CellStyle.Underline;
                    break;
                case 22:
                    _style &= ~(CellStyle.Bold | CellStyle.Faint);
                    break;
                case 23:
                    _style &= ~CellStyle.Italic;
                    break;
                case 24:
                    _style &= ~CellStyle.Underline;
                    break;
                case 25:
                    _style &= ~CellStyle.Blink;
                    break;
                case 27:
                    _style &= ~CellStyle.Inverse;
                    break;
                case 28:
                    _style &= ~CellStyle.Hidden;
                    break;
                case 29:
                    _style &= ~CellStyle.Strikethrough;
                    break;
                case >= 30 and <= 37:
                    _foreground = TerminalColor.Indexed(code - 30);
                    break;
                case 38:
                    _foreground = ExtendedColor(p, ref i) ?? _foreground;
                    break;
                case 39:
                    _foreground = default;
                    break;
                case >= 40 and <= 47:
                    _background = TerminalColor.Indexed(code - 40);
                    break;
                case 48:
                    _background = ExtendedColor(p, ref i) ?? _background;
                    break;
                case 49:
                    _background = default;
                    break;
                case >= 90 and <= 97:
                    _foreground = TerminalColor.Indexed(code - 90 + 8);
                    break;
                case >= 100 and <= 107:
                    _background = TerminalColor.Indexed(code - 100 + 8);
                    break;
                default:
                    SkipSubParameters(p, ref i);
                    break;
            }
        }
    }

    /// <summary><c>38;5;n</c>, <c>38;2;r;g;b</c> e as formas com <c>:</c> (<c>38:2::r:g:b</c>).</summary>
    private static TerminalColor? ExtendedColor(VtParameters p, ref int i)
    {
        var colon = p.IsSub(i + 1);
        var kind = p[i + 1];
        if (kind == 5)
        {
            var index = p[i + 2];
            i += 2;
            return index is >= 0 and <= 255 ? TerminalColor.Indexed(index) : null;
        }

        if (kind == 2)
        {
            var start = i + 2;
            var remaining = 0;
            for (var j = start; j < p.Count && (!colon || p.IsSub(j)); j++)
                remaining++;

            if (colon && remaining >= 4)
                start++;

            i = colon ? i + 1 + remaining : i + 4;
            return TerminalColor.FromRgb(Math.Max(0, p[start]), Math.Max(0, p[start + 1]), Math.Max(0, p[start + 2]));
        }

        SkipSubParameters(p, ref i);
        return null;
    }

    private static void SkipSubParameters(VtParameters p, ref int i)
    {
        while (i + 1 < p.Count && p.IsSub(i + 1))
            i++;
    }

    // ---- respostas ----

    private void DeviceStatusReport(int kind)
    {
        if (kind == 5)
        {
            Send("\x1b[0n");
        }
        else if (kind == 6)
        {
            var row = _screen.CursorRow - (_originMode ? _screen.ScrollTop : 0);
            Send($"\x1b[{row + 1};{_screen.CursorColumn + 1}R");
        }
    }

    private void Send(string text) => Reply?.Invoke(Encoding.ASCII.GetBytes(text));
}