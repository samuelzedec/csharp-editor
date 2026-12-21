using Avalonia;
using Avalonia.Media;

using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>
/// Modo <c>Selection</c> dos pontos de espaço: desenha <c>·</c> e <c>→</c> só sobre o texto selecionado
/// e visível. O AvaloniaEdit já cobre <c>Always</c> com <c>ShowSpaces</c>/<c>ShowTabs</c>.
/// </summary>
internal sealed class SelectionWhitespaceRenderer(TextArea textArea) : IBackgroundRenderer
{
    public bool IsEnabled { get; set; }

    public IBrush Brush { get; set; } = Brushes.Gray;

    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (!IsEnabled || textArea.Selection.IsEmpty || textView.Document is not { } document || textView.VisualLines.Count == 0)
            return;

        var visibleStart = textView.VisualLines[0].FirstDocumentLine.Offset;
        var visibleEnd = textView.VisualLines[^1].LastDocumentLine.EndOffset;
        var typeface = new Typeface(textArea.FontFamily);
        var size = textArea.FontSize;

        foreach (var segment in textArea.Selection.Segments)
        {
            var start = Math.Max(segment.StartOffset, visibleStart);
            var end = Math.Min(segment.EndOffset, visibleEnd);
            for (var offset = start; offset < end; offset++)
            {
                var glyph = document.GetCharAt(offset) switch
                {
                    ' ' => "·",
                    '\t' => "→",
                    _ => null,
                };
                if (glyph is null)
                    continue;

                var single = new TextSegment { StartOffset = offset, Length = 1 };
                foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, single))
                {
                    var text = new FormattedText(glyph, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, size, Brush);
                    var x = glyph == "·" ? rect.X + (rect.Width - text.Width) / 2 : rect.X;
                    drawingContext.DrawText(text, new Point(x, rect.Y + (rect.Height - text.Height) / 2));
                    break;
                }
            }
        }
    }
}