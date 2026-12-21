using System.Globalization;

using Avalonia;
using Avalonia.Media;

using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;

using Csharp.Editor.Core.Editing;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>Cores do diff, dos tokens do tema.</summary>
internal static class DiffColors
{
    public static IBrush? LineBackground(DiffLineKind kind) => kind switch
    {
        DiffLineKind.Added => Resource("Diff.Added.Background"),
        DiffLineKind.Removed => Resource("Diff.Removed.Background"),
        _ => null,
    };

    public static IBrush? Foreground(DiffLineKind kind) => kind switch
    {
        DiffLineKind.Added => Resource("Diff.Added.Foreground"),
        DiffLineKind.Removed => Resource("Diff.Removed.Foreground"),
        _ => Resource("Editor.Foreground.Muted"),
    };

    private static IBrush? Resource(string key) =>
        Application.Current is { } application && application.TryGetResource(key, application.ActualThemeVariant, out var brush) ? brush as IBrush : null;
}

/// <summary>Fundo das linhas removidas e adicionadas, de ponta a ponta, só nas linhas visíveis.</summary>
internal sealed class DiffRenderer : IBackgroundRenderer
{
    public IReadOnlyList<DiffLine> Lines { get; set; } = [];

    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (Lines.Count == 0)
            return;

        foreach (var visual in textView.VisualLines)
        {
            var index = visual.FirstDocumentLine.LineNumber - 1;
            if (index >= Lines.Count || DiffColors.LineBackground(Lines[index].Kind) is not { } background)
                continue;

            drawingContext.FillRectangle(background, new Rect(0, visual.VisualTop - textView.VerticalOffset, textView.Bounds.Width, visual.Height));
        }
    }
}

/// <summary>Margem da revisão: número da linha no arquivo e o sinal de removida ou adicionada.</summary>
internal sealed class DiffMargin : AbstractMargin
{
    private const double SidePadding = 8;
    private IReadOnlyList<DiffLine> _lines = [];

    public IReadOnlyList<DiffLine> Lines
    {
        get => _lines;
        set
        {
            _lines = value;
            InvalidateMeasure();
        }
    }

    protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
    {
        if (oldTextView is not null)
            oldTextView.VisualLinesChanged -= OnVisualLinesChanged;

        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView is not null)
            newTextView.VisualLinesChanged += OnVisualLinesChanged;

        InvalidateVisual();
    }

    private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();

    protected override Size MeasureOverride(Size availableSize)
    {
        var digits = Math.Max(3, Lines.Count.ToString(CultureInfo.InvariantCulture).Length);
        return new Size(Text(new string('9', digits) + " +", null).Width + (2 * SidePadding), 0);
    }

    public override void Render(DrawingContext context)
    {
        if (TextView is not { VisualLinesValid: true } textView)
            return;

        foreach (var visual in textView.VisualLines)
        {
            var index = visual.FirstDocumentLine.LineNumber - 1;
            if (index >= Lines.Count)
                break;

            var line = Lines[index];
            var top = visual.VisualTop - textView.VerticalOffset;
            if (DiffColors.LineBackground(line.Kind) is { } background)
                context.FillRectangle(background, new Rect(0, top, Bounds.Width, visual.Height));

            var sign = line.Kind switch { DiffLineKind.Added => "+", DiffLineKind.Removed => "−", _ => " " };
            var text = Text($"{line.Number.ToString(CultureInfo.InvariantCulture)} {sign}", DiffColors.Foreground(line.Kind));
            context.DrawText(text, new Point(Bounds.Width - SidePadding - text.WidthIncludingTrailingWhitespace, top));
        }
    }

    private FormattedText Text(string text, IBrush? foreground) => new(
        text,
        CultureInfo.InvariantCulture,
        FlowDirection.LeftToRight,
        new Typeface(GetValue(Avalonia.Controls.TextBlock.FontFamilyProperty)),
        GetValue(Avalonia.Controls.TextBlock.FontSizeProperty),
        foreground);
}