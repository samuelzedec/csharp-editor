using Avalonia;
using Avalonia.Media;

using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

using Csharp.Editor.Core.Diagnostics;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>Sublinhado ondulado por severidade, desenhado só nas linhas visíveis.</summary>
internal sealed class DiagnosticsRenderer : IBackgroundRenderer
{
    private static readonly IPen ErrorPen = new Pen(new SolidColorBrush(Color.Parse("#E5666A")), 1);
    private static readonly IPen WarningPen = new Pen(new SolidColorBrush(Color.Parse("#D9B36C")), 1);
    private static readonly IPen InfoPen = new Pen(new SolidColorBrush(Color.Parse("#6EA6F7")), 1);

    public IReadOnlyList<EditorDiagnostic> Diagnostics { get; set; } = [];

    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (Diagnostics.Count == 0 || textView.Document is not { } document || textView.VisualLines.Count == 0)
            return;

        var visibleStart = textView.VisualLines[0].FirstDocumentLine.Offset;
        var visibleEnd = textView.VisualLines[^1].LastDocumentLine.EndOffset;
        foreach (var diagnostic in Diagnostics)
        {
            var pen = diagnostic.Severity switch
            {
                DiagnosticSeverity.Error => ErrorPen,
                DiagnosticSeverity.Warning => WarningPen,
                DiagnosticSeverity.Information => InfoPen,
                _ => null,
            };
            if (pen is null || SegmentOf(document, diagnostic) is not { } segment)
                continue;

            if (segment.EndOffset < visibleStart || segment.StartOffset > visibleEnd)
                continue;

            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
                DrawWave(drawingContext, pen, rect);
        }
    }

    /// <summary>Diagnostic que cobre um deslocamento (para o tooltip), o mais grave primeiro.</summary>
    public EditorDiagnostic? At(TextDocument document, int offset) =>
        Diagnostics
            .Where(diagnostic => diagnostic.Severity != DiagnosticSeverity.Hint)
            .Where(diagnostic => SegmentOf(document, diagnostic) is { } segment && offset >= segment.StartOffset && offset <= segment.EndOffset)
            .OrderBy(diagnostic => diagnostic.Severity)
            .FirstOrDefault();

    /// <summary>Converte o intervalo LSP em offsets; intervalo vazio vira um caractere para continuar visível.</summary>
    public static TextSegment? SegmentOf(TextDocument document, EditorDiagnostic diagnostic)
    {
        if (document.TextLength == 0)
            return null;

        var start = OffsetOf(document, diagnostic.Range.Start.Line, diagnostic.Range.Start.Character);
        var end = OffsetOf(document, diagnostic.Range.End.Line, diagnostic.Range.End.Character);
        if (end <= start)
        {
            end = Math.Min(start + 1, document.TextLength);
            start = Math.Max(0, end - 1);
        }

        return new TextSegment { StartOffset = start, EndOffset = end };
    }

    private static int OffsetOf(TextDocument document, int line, int character)
    {
        if (line >= document.LineCount)
            return document.TextLength;

        var documentLine = document.GetLineByNumber(line + 1);
        return documentLine.Offset + Math.Clamp(character, 0, documentLine.Length);
    }

    private static void DrawWave(DrawingContext context, IPen pen, Rect rect)
    {
        const double Step = 2;
        var y = rect.Bottom - 1;
        var geometry = new StreamGeometry();
        using (var stream = geometry.Open())
        {
            stream.BeginFigure(new Point(rect.Left, y), isFilled: false);
            var up = true;
            for (var x = rect.Left + Step; x <= rect.Right + Step; x += Step, up = !up)
                stream.LineTo(new Point(x, up ? y - Step : y));
        }

        context.DrawGeometry(null, pen, geometry);
    }
}