using Avalonia;
using Avalonia.Media;

using AvaloniaEdit.Rendering;

namespace Csharp.Editor.App.Features.Debugging;

/// <summary>Fundo amarelo na linha onde o programa está parado (vermelho quando parou numa exceção).</summary>
internal sealed class ExecutionLineRenderer : IBackgroundRenderer
{
    private static readonly IBrush StopBrush = new SolidColorBrush(Color.Parse("#F2C55C"), 0.18);
    private static readonly IBrush ExceptionBrush = new SolidColorBrush(Color.Parse("#E5534B"), 0.22);

    /// <summary>Linha (base 1) parada no documento mostrado.</summary>
    public int? Line { get; set; }

    public bool IsException { get; set; }

    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (Line is not { } line || textView.Document is not { } document || line < 1 || line > document.LineCount)
            return;

        var visual = textView.VisualLines.FirstOrDefault(candidate => candidate.FirstDocumentLine.LineNumber <= line && candidate.LastDocumentLine.LineNumber >= line);
        if (visual is null)
            return;

        var top = visual.VisualTop - textView.VerticalOffset;
        drawingContext.FillRectangle(IsException ? ExceptionBrush : StopBrush, new Rect(0, top, textView.Bounds.Width, visual.Height));
    }
}

/// <summary>Linha (base 1) onde o programa parou, e se foi numa exceção.</summary>
internal sealed record ExecutionPoint(int Line, bool IsException);