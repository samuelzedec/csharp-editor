using System.ComponentModel;
using System.Globalization;
using System.Text;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;

using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Terminal.Emulation;
using Csharp.Editor.Terminal.Input;
using Csharp.Editor.Terminal.Links;
using Csharp.Editor.Terminal.Sessions;

namespace Csharp.Editor.App.Features.Terminal;

/// <summary>
/// Desenha a grade do emulador (só as linhas visíveis, células de mesmo estilo juntas) e manda o
/// teclado ao shell. Saída nova só marca a view como suja; o redesenho é um por vez, na UI thread.
/// </summary>
/// <remarks>
/// O <see cref="OnKeyDown"/> aqui é <b>entrada de texto</b> para o programa (setas, Enter,
/// Ctrl+letra), não atalho: o <see cref="KeyboardRouter"/> roda antes, na fase túnel, e o que o
/// keymap resolve nunca chega até aqui (ADR-0009, ADR-0014).
/// </remarks>
internal sealed class TerminalView : Control
{
    private const double Padding = 6;
    private const int WheelLines = 3;

    private readonly TerminalPalette _palette = TerminalPalette.Default;
    private TerminalInstanceViewModel? _viewModel;
    private ITerminalSession? _session;
    private Typeface _regular;
    private Typeface _bold;
    private Typeface _italic;
    private Typeface _boldItalic;
    private double _cellWidth = 8;
    private double _cellHeight = 16;
    private int _scrollOffset;
    private int _redrawPending;
    private bool _selecting;
    private TerminalPosition _anchor;

    /// <summary>Link sob o mouse com Mod apertado (já conferido: URL, ou arquivo que existe).</summary>
    private TerminalLink? _hoverLink;
    private TerminalLink? _pendingLink;

    private static readonly Cursor TextCursor = new(StandardCursorType.Ibeam);
    private static readonly Cursor LinkCursor = new(StandardCursorType.Hand);

    /// <summary>Cmd no macOS, Ctrl nos demais: o mesmo <c>Mod</c> do keymap.</summary>
    private static readonly KeyModifiers LinkModifier = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    public TerminalView()
    {
        Focusable = true;
        ClipToBounds = true;
        Cursor = TextCursor;
        CommandScope.SetContext(this, CommandContexts.Terminal);
        KeyboardNavigation.SetIsTabStop(this, true);
        UpdateFont(UserSettingsFontFamily, 13);
    }

    private static string UserSettingsFontFamily => Settings.UserSettings.DefaultFontFamily;

    /// <summary>Colunas e linhas que cabem no tamanho atual.</summary>
    public (int Columns, int Rows) Viewport =>
        ((int)Math.Max(0, (Bounds.Width - (2 * Padding)) / _cellWidth), (int)Math.Max(0, (Bounds.Height - (2 * Padding)) / _cellHeight));

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
            _viewModel.FocusRequested -= OnFocusRequested;
        }

        _viewModel = DataContext as TerminalInstanceViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelChanged;
            _viewModel.FocusRequested += OnFocusRequested;
            CommandScope.SetContext(this, _viewModel.FocusContext);
            UpdateFont(_viewModel.FontFamily, _viewModel.FontSize);
            if (_viewModel.TakePendingFocus())
                OnFocusRequested();
        }

        AttachSession(_viewModel?.Session);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_viewModel is null)
            return;

        switch (e.PropertyName)
        {
            case nameof(TerminalInstanceViewModel.Session):
                AttachSession(_viewModel.Session);
                break;
            case nameof(TerminalInstanceViewModel.FontFamily) or nameof(TerminalInstanceViewModel.FontSize):
                UpdateFont(_viewModel.FontFamily, _viewModel.FontSize);
                ReportViewport();
                break;
        }
    }

    private void OnFocusRequested() => Dispatcher.UIThread.Post(() => Focus(), DispatcherPriority.Input);

    private void AttachSession(ITerminalSession? session)
    {
        if (ReferenceEquals(session, _session))
            return;

        if (_session is not null)
            _session.OutputReceived -= OnOutput;

        _session = session;
        _scrollOffset = 0;
        if (session is not null)
            session.OutputReceived += OnOutput;

        InvalidateVisual();
    }

    /// <summary>Thread de leitura: só agenda um redesenho (vários pedidos viram um).</summary>
    private void OnOutput()
    {
        if (Interlocked.Exchange(ref _redrawPending, 1) == 0)
        {
            Dispatcher.UIThread.Post(() =>
            {
                Volatile.Write(ref _redrawPending, 0);
                InvalidateVisual();
            }, DispatcherPriority.Render);
        }
    }

    private void UpdateFont(string families, double size)
    {
        var family = new FontFamily(CodeFonts.Resolve(families));
        _regular = new Typeface(family);
        _bold = new Typeface(family, weight: FontWeight.Bold);
        _italic = new Typeface(family, FontStyle.Italic);
        _boldItalic = new Typeface(family, FontStyle.Italic, FontWeight.Bold);
        var probe = new FormattedText("MMMMMMMMMM", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _regular, size, null);
        _cellWidth = Math.Max(1, probe.WidthIncludingTrailingWhitespace / 10);
        _cellHeight = Math.Max(1, Math.Ceiling(probe.Height));
        InvalidateVisual();
    }

    private double FontSize => _viewModel?.FontSize ?? 13;

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        ReportViewport();
    }

    private void ReportViewport()
    {
        if (_viewModel is null || !IsEffectivelyVisible)
            return;

        var (columns, rows) = Viewport;
        _viewModel.ViewportChanged(columns, rows);
    }

    // ---- desenho ----

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(_palette.Background, new Rect(Bounds.Size));
        if (_session is not { } session)
            return;

        lock (session.SyncRoot)
        {
            var terminal = session.Emulator;
            _scrollOffset = Math.Clamp(_scrollOffset, 0, terminal.ScrollbackCount);
            var top = terminal.ScrollbackCount - _scrollOffset;
            var selection = NormalizedSelection();
            for (var row = 0; row < terminal.Rows; row++)
                DrawLine(context, terminal.GetLine(top + row), top + row, Padding + (row * _cellHeight), selection);

            if (_scrollOffset == 0 && terminal.CursorVisible)
                DrawCursor(context, terminal);

            if (_hoverLink is { } link)
                DrawLinkUnderline(context, link, top, terminal.Rows, terminal.Columns);
        }
    }

    private void DrawLinkUnderline(DrawingContext context, TerminalLink link, int top, int rows, int columns)
    {
        var pen = new Pen(_palette.Cursor, 1);
        for (var line = link.Start.Line; line <= link.End.Line; line++)
        {
            var row = line - top;
            if (row < 0 || row >= rows)
                continue;

            var from = line == link.Start.Line ? link.Start.Column : 0;
            var to = line == link.End.Line ? link.End.Column : columns - 1;
            var y = Padding + ((row + 1) * _cellHeight) - 1.5;
            context.DrawLine(pen, new Point(Padding + (from * _cellWidth), y), new Point(Padding + ((to + 1) * _cellWidth), y));
        }
    }

    private (TerminalPosition Start, TerminalPosition End)? NormalizedSelection() =>
        _viewModel?.Selection is { } selection && selection.Start != selection.End
            ? selection.Start <= selection.End ? selection : (selection.End, selection.Start)
            : null;

    private void DrawLine(DrawingContext context, TerminalLine line, int lineIndex, double y, (TerminalPosition Start, TerminalPosition End)? selection)
    {
        var cells = line.Cells;
        var text = new StringBuilder();
        var column = 0;
        while (column < cells.Length)
        {
            var first = cells[column];
            if (first.IsContinuation)
            {
                column++;
                continue;
            }

            var selected = IsSelected(selection, lineIndex, column);
            var start = column;
            text.Clear();
            text.Append(first.Text);
            var span = first.Width;
            column += Math.Max(1, (int)first.Width);
            var isolated = first.Rune >= 0x80 || first.Combining is not null;
            while (!isolated && column < cells.Length)
            {
                var cell = cells[column];
                if (cell.IsContinuation || cell.Rune >= 0x80 || cell.Combining is not null
                    || cell.Foreground != first.Foreground || cell.Background != first.Background || cell.Style != first.Style
                    || IsSelected(selection, lineIndex, column) != selected)
                {
                    break;
                }

                text.Append(cell.Text);
                span++;
                column++;
            }

            DrawRun(context, first, text.ToString(), start, span, y, selected);
        }
    }

    private static bool IsSelected((TerminalPosition Start, TerminalPosition End)? selection, int line, int column)
    {
        if (selection is not { } range)
            return false;

        var position = new TerminalPosition(line, column);
        return position >= range.Start && position <= range.End;
    }

    private void DrawRun(DrawingContext context, TerminalCell cell, string text, int column, int span, double y, bool selected)
    {
        var bold = cell.Style.HasFlag(CellStyle.Bold);
        var foreground = _palette.Brush(cell.Foreground, _palette.Foreground, bold);
        var background = _palette.Brush(cell.Background, _palette.Background);
        if (cell.Style.HasFlag(CellStyle.Inverse))
            (foreground, background) = (background, foreground);

        if (selected)
            background = _palette.Selection;

        var x = Padding + (column * _cellWidth);
        var width = span * _cellWidth;
        if (!ReferenceEquals(background, _palette.Background))
            context.FillRectangle(background, new Rect(x, y, width, _cellHeight));

        if (cell.Style.HasFlag(CellStyle.Hidden) || string.IsNullOrWhiteSpace(text))
            return;

        if (cell.Style.HasFlag(CellStyle.Faint))
            foreground = new ImmutableSolidColorBrush(foreground.Color, 0.6);

        var typeface = (bold, cell.Style.HasFlag(CellStyle.Italic)) switch
        {
            (true, true) => _boldItalic,
            (true, false) => _bold,
            (false, true) => _italic,
            _ => _regular,
        };
        var formatted = new FormattedText(text.TrimEnd(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, FontSize, foreground);
        context.DrawText(formatted, new Point(x, y));

        if (cell.Style.HasFlag(CellStyle.Underline))
            context.DrawLine(new Pen(foreground), new Point(x, y + _cellHeight - 1.5), new Point(x + width, y + _cellHeight - 1.5));

        if (cell.Style.HasFlag(CellStyle.Strikethrough))
            context.DrawLine(new Pen(foreground), new Point(x, y + (_cellHeight / 2)), new Point(x + width, y + (_cellHeight / 2)));
    }

    private void DrawCursor(DrawingContext context, TerminalEmulator terminal)
    {
        var line = terminal.GetViewportLine(terminal.CursorRow);
        var cell = line[terminal.CursorColumn];
        var width = (cell.Width == 2 ? 2 : 1) * _cellWidth;
        var rect = new Rect(Padding + (terminal.CursorColumn * _cellWidth), Padding + (terminal.CursorRow * _cellHeight), width, _cellHeight);
        if (!IsFocused)
        {
            context.DrawRectangle(new Pen(_palette.Cursor), rect.Deflate(0.5));
            return;
        }

        context.FillRectangle(_palette.Cursor, rect);
        if (cell.Rune != 0 && !cell.IsContinuation)
        {
            var typeface = cell.Style.HasFlag(CellStyle.Bold) ? _bold : _regular;
            context.DrawText(new FormattedText(cell.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, FontSize, _palette.Background), rect.TopLeft);
        }
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        _viewModel?.NotifyFocused();
        InvalidateVisual();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        InvalidateVisual();
    }

    // ---- teclado ----

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Text is not { Length: > 0 } text || text.All(char.IsControl))
            return;

        e.Handled = true;
        SendToShell(TerminalKeyEncoder.EncodeText(text, TerminalModifiers.None));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || _viewModel?.Session is not { } session || e.KeyModifiers.HasFlag(KeyModifiers.Meta))
            return;

        var modifiers = TerminalModifiers.None;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            modifiers |= TerminalModifiers.Shift;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            modifiers |= TerminalModifiers.Alt;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            modifiers |= TerminalModifiers.Control;

        if (modifiers == TerminalModifiers.Shift && e.Key is Key.PageUp or Key.PageDown)
        {
            ScrollBy(e.Key == Key.PageUp ? session.Emulator.Rows - 1 : -(session.Emulator.Rows - 1));
            e.Handled = true;
            return;
        }

        if (SpecialKey(e.Key) is { } key)
        {
            bool applicationCursor;
            lock (session.SyncRoot)
                applicationCursor = session.Emulator.ApplicationCursorKeys;

            SendToShell(TerminalKeyEncoder.Encode(key, modifiers, applicationCursor));
            e.Handled = true;
            return;
        }

        var controlOrAltOnly = modifiers.HasFlag(TerminalModifiers.Control) || (modifiers.HasFlag(TerminalModifiers.Alt) && !OperatingSystem.IsMacOS());
        if (controlOrAltOnly && Character(e.Key, modifiers.HasFlag(TerminalModifiers.Shift)) is { } character)
        {
            SendToShell(TerminalKeyEncoder.EncodeText(character.ToString(), modifiers & ~TerminalModifiers.Shift));
            e.Handled = true;
        }
    }

    private void SendToShell(byte[] data)
    {
        if (_viewModel is null || data.Length == 0)
            return;

        _scrollOffset = 0;
        _viewModel.Send(data);
        InvalidateVisual();
    }

    private static TerminalKey? SpecialKey(Key key) => key switch
    {
        Key.Enter => TerminalKey.Enter,
        Key.Tab => TerminalKey.Tab,
        Key.Back => TerminalKey.Backspace,
        Key.Escape => TerminalKey.Escape,
        Key.Up => TerminalKey.Up,
        Key.Down => TerminalKey.Down,
        Key.Left => TerminalKey.Left,
        Key.Right => TerminalKey.Right,
        Key.Home => TerminalKey.Home,
        Key.End => TerminalKey.End,
        Key.Insert => TerminalKey.Insert,
        Key.Delete => TerminalKey.Delete,
        Key.PageUp => TerminalKey.PageUp,
        Key.PageDown => TerminalKey.PageDown,
        >= Key.F1 and <= Key.F12 => TerminalKey.F1 + (key - Key.F1),
        _ => null,
    };

    private static char? Character(Key key, bool shift) => key switch
    {
        >= Key.A and <= Key.Z => (char)((shift ? 'A' : 'a') + (key - Key.A)),
        >= Key.D0 and <= Key.D9 => (char)('0' + (key - Key.D0)),
        Key.Space => ' ',
        Key.OemOpenBrackets => '[',
        Key.OemCloseBrackets => ']',
        Key.OemPipe or Key.OemBackslash => '\\',
        Key.OemMinus => shift ? '_' : '-',
        Key.OemQuestion => shift ? '?' : '/',
        _ => null,
    };

    // ---- mouse ----

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (_viewModel is null || _session is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        var position = HitTest(e.GetPosition(this));
        if (e.KeyModifiers.HasFlag(LinkModifier) && LinkAt(position) is { } link)
        {
            if (_viewModel.OpenLink is { } open && open.CanExecute(link))
                open.Execute(link);

            e.Handled = true;
            return;
        }

        if (e.ClickCount == 2)
        {
            _viewModel.Selection = WordAt(position);
        }
        else
        {
            _anchor = position;
            _viewModel.Selection = (position, position);
            _selecting = true;
            e.Pointer.Capture(this);
        }

        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_selecting)
            UpdateHover(e.GetPosition(this), e.KeyModifiers);

        if (!_selecting || _viewModel is null)
            return;

        _viewModel.Selection = (_anchor, HitTest(e.GetPosition(this)));
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_selecting)
            return;

        _selecting = false;
        e.Pointer.Capture(null);
        if (_viewModel is { Selection: { } selection } && selection.Start == selection.End)
            _viewModel.Selection = null;

        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_session is not { } session || e.Delta.Y == 0)
            return;

        e.Handled = true;
        bool alternate, applicationCursor;
        lock (session.SyncRoot)
            (alternate, applicationCursor) = (session.Emulator.IsAlternateScreen, session.Emulator.ApplicationCursorKeys);

        var lines = (int)Math.Round(e.Delta.Y * WheelLines);
        if (lines == 0)
            lines = Math.Sign(e.Delta.Y);

        if (alternate)
        {
            // Programas de tela cheia (less, vim) não têm histórico: a roda vira setas, como no xterm.
            var key = lines > 0 ? TerminalKey.Up : TerminalKey.Down;
            for (var i = 0; i < Math.Abs(lines); i++)
                _viewModel?.Send(TerminalKeyEncoder.Encode(key, TerminalModifiers.None, applicationCursor));

            return;
        }

        ScrollBy(lines);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        SetHover(null);
    }

    // ---- links ----

    private TerminalLink? LinkAt(TerminalPosition position)
    {
        if (_session is not { } session)
            return null;

        TerminalLogicalLine line;
        lock (session.SyncRoot)
        {
            if (position.Line < 0 || position.Line >= session.Emulator.LineCount)
                return null;

            line = session.Emulator.GetLogicalLine(position.Line);
        }

        return TerminalLinkDetector.At(line, position);
    }

    /// <summary>
    /// Sublinha o link sob o mouse enquanto o Mod está apertado. Arquivo só vira link se existir:
    /// a checagem roda fora da UI thread e o sublinhado aparece quando ela volta.
    /// </summary>
    private void UpdateHover(Point point, KeyModifiers modifiers)
    {
        var link = modifiers.HasFlag(LinkModifier) ? LinkAt(HitTest(point)) : null;
        if (link is null)
        {
            _pendingLink = null;
            SetHover(null);
            return;
        }

        if (link == _hoverLink || link == _pendingLink)
            return;

        if (link.Kind == TerminalLinkKind.Url)
        {
            _pendingLink = null;
            SetHover(link);
            return;
        }

        SetHover(null);
        _pendingLink = link;
        _ = ConfirmFileLinkAsync(link);
    }

    private async Task ConfirmFileLinkAsync(TerminalLink link)
    {
        if (_viewModel?.Links is not { } links)
            return;

        var path = await links.ResolveAsync(link.Target, _viewModel.WorkingDirectory);
        if (path is not null && _pendingLink == link)
        {
            _pendingLink = null;
            SetHover(link);
        }
    }

    private void SetHover(TerminalLink? link)
    {
        if (link == _hoverLink)
            return;

        _hoverLink = link;
        Cursor = link is null ? TextCursor : LinkCursor;
        InvalidateVisual();
    }

    private void ScrollBy(int lines)
    {
        _scrollOffset = Math.Max(0, _scrollOffset + lines);
        InvalidateVisual();
    }

    private TerminalPosition HitTest(Point point)
    {
        if (_session is not { } session)
            return default;

        lock (session.SyncRoot)
        {
            var terminal = session.Emulator;
            var column = Math.Clamp((int)((point.X - Padding) / _cellWidth), 0, terminal.Columns - 1);
            var row = Math.Clamp((int)((point.Y - Padding) / _cellHeight), 0, terminal.Rows - 1);
            var offset = Math.Clamp(_scrollOffset, 0, terminal.ScrollbackCount);
            return new TerminalPosition(terminal.ScrollbackCount - offset + row, column);
        }
    }

    private (TerminalPosition, TerminalPosition) WordAt(TerminalPosition position)
    {
        if (_session is not { } session)
            return (position, position);

        lock (session.SyncRoot)
        {
            var line = session.Emulator.GetLine(Math.Clamp(position.Line, 0, session.Emulator.LineCount - 1));
            static bool IsWord(TerminalCell cell) => cell.Rune != 0 && !char.IsWhiteSpace((char)Math.Min(cell.Rune, 0xFFFF));
            if (position.Column >= line.Length || !IsWord(line[position.Column]))
                return (position, position);

            var (start, end) = (position.Column, position.Column);
            while (start > 0 && IsWord(line[start - 1]))
                start--;

            while (end < line.Length - 1 && IsWord(line[end + 1]))
                end++;

            return (position with { Column = start }, position with { Column = end });
        }
    }
}