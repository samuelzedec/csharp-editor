using Avalonia;
using Avalonia.Input;
using Avalonia.Media;

using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>Margem com a lâmpada de ações rápidas na linha do cursor; clicar = <c>Alt+Enter</c>.</summary>
internal sealed class LightbulbMargin : AbstractMargin
{
    private const double Size = 14;
    private static readonly IBrush RefactorBrush = new SolidColorBrush(Color.Parse("#E2C08D"));
    private static readonly IBrush FixBrush = new SolidColorBrush(Color.Parse("#E5666A"));
    private static readonly IPen BasePen = new Pen(new SolidColorBrush(Color.Parse("#9DA0A6")), 1.2);

    /// <summary>Linha 1-based; nulo = sem lâmpada.</summary>
    public int? Line
    {
        get;
        set
        {
            field = value;
            InvalidateVisual();
        }
    }

    public bool IsFix
    {
        get;
        set
        {
            field = value;
            InvalidateVisual();
        }
    }

    public event Action? Clicked;

    protected override Size MeasureOverride(Size availableSize) => new(Size + 2, 0);

    protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
    {
        if (oldTextView is not null)
            oldTextView.VisualLinesChanged -= OnVisualLinesChanged;

        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView is not null)
            newTextView.VisualLinesChanged += OnVisualLinesChanged;
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Top() is not { } top)
            return;

        var center = new Point(Bounds.Width / 2, top + 5.5);
        context.DrawEllipse(IsFix ? FixBrush : RefactorBrush, null, center, 4, 4);
        context.DrawLine(BasePen, new Point(center.X - 2, top + 11), new Point(center.X + 2, top + 11));
        context.DrawLine(BasePen, new Point(center.X - 1.5, top + 13), new Point(center.X + 1.5, top + 13));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Top() is { } top && e.GetPosition(this).Y is var y && y >= top && y <= top + Size)
        {
            e.Handled = true;
            Clicked?.Invoke();
        }
    }

    /// <summary>Topo da lâmpada na margem, centralizada na linha, se a linha estiver visível.</summary>
    private double? Top()
    {
        if (Line is not { } line || TextView is not { VisualLinesValid: true } view)
            return null;

        var visual = view.VisualLines.FirstOrDefault(candidate => candidate.FirstDocumentLine.LineNumber == line);
        if (visual is null)
            return null;

        return visual.VisualTop - view.VerticalOffset + Math.Max(0, (visual.Height - Size) / 2);
    }

    private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();
}