using Avalonia;
using Avalonia.Input;
using Avalonia.Media;

using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;

namespace Csharp.Editor.App.Features.Debugging;

/// <summary>
/// Margem de breakpoints (Fase 1E, E3): bolinha vermelha por breakpoint (vazada se desabilitado, cinza se o
/// debugger não aceitou, com um ponto claro se tem condição) e a seta amarela da linha onde o programa parou.
/// Clique alterna o breakpoint da linha; clique direito num breakpoint abre as opções dele.
/// </summary>
internal sealed class BreakpointMargin : AbstractMargin
{
    private const double MarginWidth = 16;
    private const double Radius = 5;
    private static readonly IBrush EnabledBrush = new SolidColorBrush(Color.Parse("#E5534B"));
    private static readonly IBrush UnverifiedBrush = new SolidColorBrush(Color.Parse("#8A8F98"));
    private static readonly IPen DisabledPen = new Pen(new SolidColorBrush(Color.Parse("#E5534B")), 1.5);
    private static readonly IBrush ConditionBrush = new SolidColorBrush(Color.Parse("#F5F5F5"));
    private static readonly IBrush ExecutionBrush = new SolidColorBrush(Color.Parse("#F2C55C"));
    private static readonly IPen ExecutionPen = new Pen(new SolidColorBrush(Color.Parse("#1E1E1E")), 0.8);

    public IReadOnlyList<Breakpoint> Breakpoints
    {
        get;
        set
        {
            field = value;
            InvalidateVisual();
        }
    } = [];

    /// <summary>Linha (base 1) onde o programa está parado neste arquivo.</summary>
    public int? ExecutionLine
    {
        get;
        set
        {
            field = value;
            InvalidateVisual();
        }
    }

    /// <summary>Clique esquerdo numa linha: alternar o breakpoint dela.</summary>
    public event Action<int>? LineClicked;

    /// <summary>Clique direito num breakpoint, com o ponto do clique nesta margem.</summary>
    public event Action<Breakpoint, Point>? BreakpointMenuRequested;

    protected override Size MeasureOverride(Size availableSize) => new(MarginWidth, 0);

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
        foreach (var breakpoint in Breakpoints)
        {
            if (Middle(breakpoint.Line) is not { } middle)
                continue;

            var center = new Point(Bounds.Width / 2, middle);
            if (!breakpoint.IsEnabled)
                context.DrawEllipse(null, DisabledPen, center, Radius - 0.75, Radius - 0.75);
            else
                context.DrawEllipse(breakpoint.Status == BreakpointStatus.Unverified ? UnverifiedBrush : EnabledBrush, null, center, Radius, Radius);

            if (breakpoint is { HasCondition: true, IsEnabled: true })
                context.DrawEllipse(ConditionBrush, null, center, 1.6, 1.6);
        }

        if (ExecutionLine is { } line && Middle(line) is { } top)
            context.DrawGeometry(ExecutionBrush, ExecutionPen, Arrow(2, top));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (LineAt(e.GetPosition(this).Y) is not { } line)
            return;

        e.Handled = true;
        var properties = e.GetCurrentPoint(this).Properties;
        if (properties.IsRightButtonPressed)
        {
            if (Breakpoints.FirstOrDefault(breakpoint => breakpoint.Line == line) is { } breakpoint)
                BreakpointMenuRequested?.Invoke(breakpoint, e.GetPosition(this));
        }
        else if (properties.IsLeftButtonPressed)
        {
            LineClicked?.Invoke(line);
        }
    }

    private int? LineAt(double y)
    {
        if (TextView is not { VisualLinesValid: true } view)
            return null;

        return view.GetVisualLineFromVisualTop(y + view.VerticalOffset)?.FirstDocumentLine.LineNumber;
    }

    /// <summary>Meio vertical da linha, se ela estiver visível.</summary>
    private double? Middle(int line)
    {
        if (TextView is not { VisualLinesValid: true } view)
            return null;

        var visual = view.VisualLines.FirstOrDefault(candidate => candidate.FirstDocumentLine.LineNumber == line);
        if (visual is null)
            return null;

        return visual.VisualTop - view.VerticalOffset + Math.Min(visual.Height, view.DefaultLineHeight) / 2;
    }

    private static StreamGeometry Arrow(double left, double middle)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        context.BeginFigure(new Point(left, middle - 3), true);
        context.LineTo(new Point(left + 6, middle - 3));
        context.LineTo(new Point(left + 11, middle));
        context.LineTo(new Point(left + 6, middle + 3));
        context.LineTo(new Point(left, middle + 3));
        context.EndFigure(true);
        return geometry;
    }

    private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();
}