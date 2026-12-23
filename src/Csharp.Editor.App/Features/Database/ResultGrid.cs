using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

using Csharp.Editor.Core.Data;

namespace Csharp.Editor.App.Features.Database;

/// <summary>Coluna da grade: nome, tipo para alinhar e marcar, e se a célula é link (chave estrangeira).</summary>
internal sealed record GridColumn(string Name, string? DataType, ColumnType Type, bool IsLink = false);

/// <summary>O que a grade mostra. Imutável: cada página nova é um <see cref="GridData"/> novo.</summary>
internal sealed record GridData(IReadOnlyList<GridColumn> Columns, IReadOnlyList<string?[]> Rows)
{
    public static readonly GridData Empty = new([], []);

    /// <summary>Número da primeira linha na coluna de números (a página começa no deslocamento).</summary>
    public int FirstRowNumber { get; init; } = 1;

    /// <summary>Células cortadas: mostram reticências e o valor completo vem pelo painel de valor.</summary>
    public IReadOnlySet<(int Row, int Column)> Truncated { get; init; } = new HashSet<(int, int)>();

    public int? SortColumn { get; init; }

    public bool SortDescending { get; init; }
}

/// <summary>Célula da grade; <see cref="Modifier"/> diz se Mod (⌘ ou Ctrl) estava apertado.</summary>
internal sealed class GridCellEventArgs(int row, int column, bool modifier) : EventArgs
{
    public int Row { get; } = row;

    public int Column { get; } = column;

    public bool Modifier { get; } = modifier;
}

/// <summary>
/// Grade só leitura desenhada à mão: cabeçalho e números de linha fixos, só as linhas visíveis são
/// desenhadas, sem reflection (AOT). Setas movem a célula selecionada como num campo de texto; atalhos de
/// verdade (copiar) vêm do keymap pelo contexto <c>databaseGrid</c>.
/// </summary>
internal sealed class ResultGrid : Control
{
    public static readonly StyledProperty<GridData?> DataProperty = AvaloniaProperty.Register<ResultGrid, GridData?>(nameof(Data));

    /// <summary>Falso quando quem usa a grade já mostra o próprio aviso de vazio.</summary>
    public static readonly StyledProperty<bool> ShowsEmptyTextProperty = AvaloniaProperty.Register<ResultGrid, bool>(nameof(ShowsEmptyText), defaultValue: true);

    private const double RowHeight = 22;
    private const double HeaderHeight = 26;
    private const double CellPadding = 8;
    private const double MinColumnWidth = 56;
    private const double MaxColumnWidth = 420;
    private const double FontSize = 12;
    private const double ResizeGrip = 4;
    private const double SortRoom = 14;
    private const int SampleRows = 200;
    private const int MaxDrawnChars = 400;

    private readonly ScrollBar _vertical = new() { Orientation = Orientation.Vertical, AllowAutoHide = false };
    private readonly ScrollBar _horizontal = new() { Orientation = Orientation.Horizontal, AllowAutoHide = false };
    private double[] _widths = [];
    private double _charWidth = 7;
    private Typeface _typeface = new(FontFamily.Default);
    private Typeface _headerTypeface = new(FontFamily.Default, weight: FontWeight.SemiBold);
    private double _numbersWidth = 40;
    private (int Row, int Column)? _selected;
    private int? _resizing;
    private double _resizeStart;
    private double _resizeWidth;
    private bool _syncingBars;

    static ResultGrid()
    {
        FocusableProperty.OverrideDefaultValue<ResultGrid>(true);
        ClipToBoundsProperty.OverrideDefaultValue<ResultGrid>(true);
        AffectsRender<ResultGrid>(DataProperty, ShowsEmptyTextProperty);
    }

    public ResultGrid()
    {
        VisualChildren.Add(_vertical);
        VisualChildren.Add(_horizontal);
        LogicalChildren.Add(_vertical);
        LogicalChildren.Add(_horizontal);
        _vertical.PropertyChanged += OnBarChanged;
        _horizontal.PropertyChanged += OnBarChanged;
    }

    public bool ShowsEmptyText
    {
        get => GetValue(ShowsEmptyTextProperty);
        set => SetValue(ShowsEmptyTextProperty, value);
    }

    public GridData? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    /// <summary>A célula selecionada mudou (clique ou setas).</summary>
    public event EventHandler<GridCellEventArgs>? CellSelected;

    /// <summary>Duplo clique, ou Mod+clique, numa célula: o dono decide (seguir a chave estrangeira).</summary>
    public event EventHandler<GridCellEventArgs>? CellActivated;

    /// <summary>Clique no cabeçalho de uma coluna (ordenar).</summary>
    public event EventHandler<GridCellEventArgs>? HeaderClicked;

    public (int Row, int Column)? SelectedCell => _selected;

    private double OffsetX => _horizontal.Value;

    private double OffsetY => _vertical.Value;

    private double ContentWidth => _numbersWidth + _widths.Sum();

    private double ContentHeight => (Data?.Rows.Count ?? 0) * RowHeight;

    private double BarSize => 10;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (this.TryFindResource("Font.Code", ActualThemeVariant, out var font) && font is FontFamily family)
            _typeface = new Typeface(family);

        _headerTypeface = new Typeface(FontFamily.Default, weight: FontWeight.SemiBold);
        var probe = new FormattedText("MMMMMMMMMM", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, FontSize, null);
        _charWidth = Math.Max(1, probe.WidthIncludingTrailingWhitespace / 10);
        Measure();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DataProperty)
        {
            var old = change.GetOldValue<GridData?>();
            var keepWidths = old is not null && change.GetNewValue<GridData?>() is { } current && SameColumns(old, current);
            if (!keepWidths)
            {
                _horizontal.Value = 0;
                _selected = null;
            }
            else if (_selected is { } cell && cell.Row >= (Data?.Rows.Count ?? 0))
            {
                _selected = null;
            }

            _vertical.Value = 0;
            Measure(keepWidths);
        }
    }

    private static bool SameColumns(GridData a, GridData b) =>
        a.Columns.Count == b.Columns.Count && a.Columns.Zip(b.Columns).All(pair => pair.First.Name == pair.Second.Name);

    /// <summary>Largura de cada coluna pelo maior texto do cabeçalho e de uma amostra das linhas.</summary>
    private void Measure(bool keepWidths = false)
    {
        var data = Data ?? GridData.Empty;
        var lastNumber = data.FirstRowNumber + Math.Max(0, data.Rows.Count - 1);
        _numbersWidth = Math.Max(36, (lastNumber.ToString(CultureInfo.InvariantCulture).Length * _charWidth) + (CellPadding * 2));
        if (!keepWidths || _widths.Length != data.Columns.Count)
        {
            _widths = new double[data.Columns.Count];
            for (var column = 0; column < data.Columns.Count; column++)
            {
                var header = new FormattedText(data.Columns[column].Name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _headerTypeface, FontSize, null);
                var chars = 4;
                for (var row = 0; row < Math.Min(SampleRows, data.Rows.Count); row++)
                    chars = Math.Max(chars, data.Rows[row] is { } values && column < values.Length ? values[column]?.Length ?? 4 : 4);

                var width = Math.Max(header.WidthIncludingTrailingWhitespace + (CellPadding * 2) + SortRoom, (Math.Min(chars, 80) * _charWidth) + (CellPadding * 2));
                _widths[column] = Math.Clamp(width, MinColumnWidth, MaxColumnWidth);
            }
        }

        UpdateBars();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _vertical.Measure(availableSize);
        _horizontal.Measure(availableSize);
        return new Size(
            double.IsInfinity(availableSize.Width) ? Math.Min(ContentWidth, 800) : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? Math.Min(ContentHeight + HeaderHeight, 400) : availableSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _vertical.Arrange(new Rect(finalSize.Width - BarSize, HeaderHeight, BarSize, Math.Max(0, finalSize.Height - HeaderHeight - BarSize)));
        _horizontal.Arrange(new Rect(_numbersWidth, finalSize.Height - BarSize, Math.Max(0, finalSize.Width - _numbersWidth - BarSize), BarSize));
        UpdateBars(finalSize);
        return finalSize;
    }

    private Size ViewportSize(Size size) =>
        new(Math.Max(0, size.Width - _numbersWidth - BarSize), Math.Max(0, size.Height - HeaderHeight - BarSize));

    private void UpdateBars() => UpdateBars(Bounds.Size);

    private void UpdateBars(Size size)
    {
        var viewport = ViewportSize(size);
        _syncingBars = true;
        try
        {
            _vertical.ViewportSize = viewport.Height;
            _vertical.Maximum = Math.Max(0, ContentHeight - viewport.Height);
            _vertical.SmallChange = RowHeight;
            _vertical.LargeChange = Math.Max(RowHeight, viewport.Height - RowHeight);
            _vertical.IsVisible = _vertical.Maximum > 0;
            _horizontal.ViewportSize = viewport.Width;
            _horizontal.Maximum = Math.Max(0, ContentWidth - _numbersWidth - viewport.Width);
            _horizontal.SmallChange = _charWidth * 4;
            _horizontal.LargeChange = Math.Max(_charWidth, viewport.Width - 40);
            _horizontal.IsVisible = _horizontal.Maximum > 0;
        }
        finally
        {
            _syncingBars = false;
        }
    }

    private void OnBarChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (!_syncingBars && e.Property == RangeBase.ValueProperty)
            InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var horizontal = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? e.Delta.Y : e.Delta.X;
        var vertical = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 0 : e.Delta.Y;
        _vertical.Value = Math.Clamp(_vertical.Value - (vertical * RowHeight * 3), 0, _vertical.Maximum);
        _horizontal.Value = Math.Clamp(_horizontal.Value - (horizontal * _charWidth * 8), 0, _horizontal.Maximum);
        e.Handled = true;
    }

    // ---- ponteiro ----

    private int? ColumnAt(double x)
    {
        if (x < _numbersWidth)
            return null;

        var left = _numbersWidth - OffsetX;
        for (var column = 0; column < _widths.Length; column++)
        {
            if (x >= left && x < left + _widths[column])
                return column;

            left += _widths[column];
        }

        return null;
    }

    private int? ResizeEdgeAt(double x)
    {
        var right = _numbersWidth - OffsetX;
        for (var column = 0; column < _widths.Length; column++)
        {
            right += _widths[column];
            if (Math.Abs(x - right) <= ResizeGrip && right > _numbersWidth)
                return column;
        }

        return null;
    }

    private int? RowAt(double y)
    {
        if (y < HeaderHeight || Data is not { } data)
            return null;

        var row = (int)((y - HeaderHeight + OffsetY) / RowHeight);
        return row >= 0 && row < data.Rows.Count ? row : null;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        if (_resizing is { } column)
        {
            _widths[column] = Math.Clamp(_resizeWidth + (point.X - _resizeStart), MinColumnWidth / 2, MaxColumnWidth * 3);
            UpdateBars();
            InvalidateVisual();
            return;
        }

        var overLink = point.Y > HeaderHeight && ColumnAt(point.X) is { } linkColumn && Data?.Columns[linkColumn].IsLink == true && RowAt(point.Y) is not null;
        Cursor = point.Y <= HeaderHeight && ResizeEdgeAt(point.X) is not null
            ? new Cursor(StandardCursorType.SizeWestEast)
            : overLink && e.KeyModifiers.HasFlag(Shortcut) ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
    }

    private static KeyModifiers Shortcut => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetPosition(this);
        if (point.Y <= HeaderHeight)
        {
            if (ResizeEdgeAt(point.X) is { } edge)
            {
                (_resizing, _resizeStart, _resizeWidth) = (edge, point.X, _widths[edge]);
                e.Pointer.Capture(this);
            }
            else if (ColumnAt(point.X) is { } header)
            {
                HeaderClicked?.Invoke(this, new GridCellEventArgs(-1, header, false));
            }

            e.Handled = true;
            return;
        }

        if (RowAt(point.Y) is not { } row || ColumnAt(point.X) is not { } column)
            return;

        Select(row, column);
        var modifier = e.KeyModifiers.HasFlag(Shortcut);
        if (modifier || e.ClickCount == 2)
            CellActivated?.Invoke(this, new GridCellEventArgs(row, column, modifier));

        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_resizing is not null)
        {
            _resizing = null;
            e.Pointer.Capture(null);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Data is not { Rows.Count: > 0 } data || e.KeyModifiers != KeyModifiers.None)
            return;

        var (row, column) = _selected ?? (0, 0);
        var visibleRows = Math.Max(1, (int)(ViewportSize(Bounds.Size).Height / RowHeight) - 1);
        (row, column) = e.Key switch
        {
            Key.Up => (row - 1, column),
            Key.Down => (row + 1, column),
            Key.Left => (row, column - 1),
            Key.Right => (row, column + 1),
            Key.PageUp => (row - visibleRows, column),
            Key.PageDown => (row + visibleRows, column),
            Key.Home => (row, 0),
            Key.End => (row, data.Columns.Count - 1),
            _ => (-1, -1),
        };

        if (row == -1 && column == -1)
            return;

        Select(Math.Clamp(row, 0, data.Rows.Count - 1), Math.Clamp(column, 0, data.Columns.Count - 1));
        e.Handled = true;
    }

    private void Select(int row, int column)
    {
        _selected = (row, column);
        ScrollIntoView(row, column);
        InvalidateVisual();
        CellSelected?.Invoke(this, new GridCellEventArgs(row, column, false));
    }

    private void ScrollIntoView(int row, int column)
    {
        var viewport = ViewportSize(Bounds.Size);
        var top = row * RowHeight;
        if (top < OffsetY)
            _vertical.Value = top;
        else if (top + RowHeight > OffsetY + viewport.Height)
            _vertical.Value = Math.Min(_vertical.Maximum, top + RowHeight - viewport.Height);

        var left = _widths.Take(column).Sum();
        var right = left + _widths[column];
        if (left < OffsetX)
            _horizontal.Value = left;
        else if (right > OffsetX + viewport.Width)
            _horizontal.Value = Math.Min(_horizontal.Maximum, right - viewport.Width);
    }

    // ---- desenho ----

    private IBrush Brush(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : fallback;

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        var background = Brush("Editor.Background.Editor", Brushes.Black);
        var foreground = Brush("Editor.Foreground", Brushes.White);
        var muted = Brush("Editor.Foreground.Muted", Brushes.Gray);
        var accent = Brush("Editor.Accent", Brushes.SteelBlue);
        var border = new Pen(Brush("Editor.Border", Brushes.DimGray), 1);
        var header = Brush("Editor.Background.Panel", Brushes.Black);
        var selection = Brush("Editor.Background.Selection", Brushes.DarkBlue);
        var stripe = Brush("Editor.Background.Raised", Brushes.Black);
        context.FillRectangle(background, new Rect(size));

        var data = Data ?? GridData.Empty;
        var viewport = ViewportSize(size);
        var firstRow = Math.Max(0, (int)(OffsetY / RowHeight));
        var lastRow = Math.Min(data.Rows.Count - 1, (int)((OffsetY + viewport.Height) / RowHeight) + 1);

        using (context.PushClip(new Rect(_numbersWidth, HeaderHeight, Math.Max(0, size.Width - _numbersWidth), Math.Max(0, size.Height - HeaderHeight))))
        {
            for (var row = firstRow; row <= lastRow; row++)
            {
                var y = HeaderHeight + (row * RowHeight) - OffsetY;
                if (row % 2 == 1)
                    context.FillRectangle(stripe, new Rect(_numbersWidth, y, size.Width, RowHeight));

                var x = _numbersWidth - OffsetX;
                var values = data.Rows[row];
                for (var column = 0; column < data.Columns.Count; column++)
                {
                    var width = _widths[column];
                    if (x + width >= _numbersWidth && x <= size.Width)
                    {
                        var cell = new Rect(x, y, width, RowHeight);
                        if (_selected == (row, column))
                            context.FillRectangle(selection, cell);

                        var value = column < values.Length ? values[column] : null;
                        DrawCell(context, cell, data.Columns[column], value, data.Truncated.Contains((row, column)), foreground, muted, accent);
                        context.DrawLine(border, new Point(x + width - 0.5, y), new Point(x + width - 0.5, y + RowHeight));
                    }

                    x += width;
                }
            }
        }

        context.FillRectangle(header, new Rect(0, HeaderHeight, _numbersWidth, size.Height));
        using (context.PushClip(new Rect(0, HeaderHeight, _numbersWidth, Math.Max(0, size.Height - HeaderHeight))))
        {
            for (var row = firstRow; row <= lastRow; row++)
            {
                var y = HeaderHeight + (row * RowHeight) - OffsetY;
                var number = Text((data.FirstRowNumber + row).ToString(CultureInfo.InvariantCulture), _typeface, muted);
                context.DrawText(number, new Point(_numbersWidth - CellPadding - number.WidthIncludingTrailingWhitespace, y + ((RowHeight - number.Height) / 2)));
            }
        }

        context.DrawLine(border, new Point(_numbersWidth - 0.5, 0), new Point(_numbersWidth - 0.5, size.Height));
        context.FillRectangle(header, new Rect(0, 0, size.Width, HeaderHeight));
        using (context.PushClip(new Rect(_numbersWidth, 0, Math.Max(0, size.Width - _numbersWidth), HeaderHeight)))
        {
            var x = _numbersWidth - OffsetX;
            for (var column = 0; column < data.Columns.Count; column++)
            {
                var width = _widths[column];
                if (x + width >= _numbersWidth && x <= size.Width)
                {
                    var title = Text(data.Columns[column].Name, _headerTypeface, data.Columns[column].IsLink ? accent : foreground, width - (CellPadding * 2) - (data.SortColumn == column ? SortRoom : 0));
                    context.DrawText(title, new Point(x + CellPadding, (HeaderHeight - title.Height) / 2));
                    if (data.SortColumn == column)
                    {
                        var arrow = Text(data.SortDescending ? "↓" : "↑", _headerTypeface, accent);
                        context.DrawText(arrow, new Point(x + width - CellPadding - arrow.WidthIncludingTrailingWhitespace, (HeaderHeight - arrow.Height) / 2));
                    }

                    context.DrawLine(border, new Point(x + width - 0.5, 4), new Point(x + width - 0.5, HeaderHeight - 4));
                }

                x += width;
            }
        }

        context.DrawLine(border, new Point(0, HeaderHeight - 0.5), new Point(size.Width, HeaderHeight - 0.5));
        if (ShowsEmptyText && data.Columns.Count > 0 && data.Rows.Count == 0)
        {
            var empty = Text("Nenhuma linha", new Typeface(FontFamily.Default), muted);
            context.DrawText(empty, new Point(_numbersWidth + CellPadding, HeaderHeight + CellPadding));
        }
    }

    private void DrawCell(DrawingContext context, Rect cell, GridColumn column, string? value, bool truncated, IBrush foreground, IBrush muted, IBrush accent)
    {
        var room = cell.Width - (CellPadding * 2);
        if (room <= 0)
            return;

        FormattedText text;
        if (value is null)
        {
            text = Text("NULL", new Typeface(_typeface.FontFamily, FontStyle.Italic), muted, room);
        }
        else
        {
            var chars = Math.Max(1, Math.Min(MaxDrawnChars, (int)(room / _charWidth)));
            var display = Flatten(value, chars + 1);
            if (truncated && display.Length <= chars)
                display += "…";

            text = Text(display, _typeface, column.IsLink ? accent : foreground, room);
            if (column.IsLink)
                text.SetTextDecorations(TextDecorations.Underline);
        }

        var x = column.Type == ColumnType.Number && value is not null
            ? cell.Right - CellPadding - Math.Min(room, text.WidthIncludingTrailingWhitespace)
            : cell.X + CellPadding;
        context.DrawText(text, new Point(x, cell.Y + ((RowHeight - text.Height) / 2)));
    }

    /// <summary>Uma linha só: quebras viram <c>↵</c>, tabulações viram espaço, e corta no que cabe.</summary>
    internal static string Flatten(string value, int limit)
    {
        var span = value.AsSpan(0, Math.Min(value.Length, limit));
        if (span.IndexOfAny('\n', '\r', '\t') < 0)
            return span.ToString();

        return string.Create(span.Length, value, (buffer, source) =>
        {
            for (var index = 0; index < buffer.Length; index++)
                buffer[index] = source[index] switch { '\n' => '↵', '\r' => ' ', '\t' => ' ', var other => other };
        });
    }

    private static FormattedText Text(string text, Typeface typeface, IBrush brush, double maxWidth = double.PositiveInfinity)
    {
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, FontSize, brush)
        {
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
        };
        if (!double.IsInfinity(maxWidth))
            formatted.MaxTextWidth = Math.Max(1, maxWidth);

        return formatted;
    }
}