using Avalonia;
using Avalonia.Input;
using Avalonia.Media;

using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;

using Csharp.Editor.App.Features.Tests;
using Csharp.Editor.Core.Testing;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>
/// Margem com o ícone de executar em testes (triângulo) e classes de teste (triângulo duplo), na cor do
/// último resultado. Clicar abre o menu Executar.
/// </summary>
internal sealed class TestMargin : AbstractMargin
{
    private const double Size = 14;
    private static readonly IBrush NotRunBrush = new SolidColorBrush(Color.Parse("#7BC98F"), 0.55);
    private static readonly IBrush PassedBrush = new SolidColorBrush(Color.Parse("#7BC98F"));
    private static readonly IBrush FailedBrush = new SolidColorBrush(Color.Parse("#E5666A"));
    private static readonly IBrush SkippedBrush = new SolidColorBrush(Color.Parse("#D9B36C"));
    private static readonly IBrush RunningBrush = new SolidColorBrush(Color.Parse("#6EA6F7"));
    private static readonly IBrush CancelledBrush = new SolidColorBrush(Color.Parse("#8A8F98"));
    private static readonly IPen BadgePen = new Pen(new SolidColorBrush(Color.Parse("#181818")), 1);

    public IReadOnlyList<TestMarker> Markers
    {
        get;
        set
        {
            field = value;
            InvalidateVisual();
        }
    } = [];

    /// <summary>Clique num marcador, com o ponto do clique nesta margem.</summary>
    public event Action<TestMarker, Point>? MarkerClicked;

    protected override Size MeasureOverride(Size availableSize) => new(Markers.Count > 0 ? Size + 2 : 0, 0);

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
        foreach (var marker in Markers)
        {
            if (Top(marker) is not { } top)
                continue;

            var brush = BrushFor(marker.Outcome);
            var left = (Bounds.Width - Size) / 2;
            if (marker.IsClass)
            {
                context.DrawGeometry(brush, null, Triangle(left, top + 3, 6, 8));
                context.DrawGeometry(brush, null, Triangle(left + 6, top + 3, 6, 8));
            }
            else
            {
                context.DrawGeometry(brush, null, Triangle(left + 2, top + 2, 9, 10));
            }

            if (marker.Outcome is TestOutcome.Passed or TestOutcome.Failed)
                context.DrawEllipse(brush, BadgePen, new Point(left + Size - 2, top + Size - 2), 2.5, 2.5);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var position = e.GetPosition(this);
        foreach (var marker in Markers)
        {
            if (Top(marker) is { } top && position.Y >= top && position.Y <= top + Size)
            {
                e.Handled = true;
                MarkerClicked?.Invoke(marker, position);
                return;
            }
        }
    }

    private static IBrush BrushFor(TestOutcome outcome) => outcome switch
    {
        TestOutcome.Passed => PassedBrush,
        TestOutcome.Failed => FailedBrush,
        TestOutcome.Skipped => SkippedBrush,
        TestOutcome.Running => RunningBrush,
        TestOutcome.Cancelled => CancelledBrush,
        _ => NotRunBrush,
    };

    private static StreamGeometry Triangle(double left, double top, double width, double height)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        context.BeginFigure(new Point(left, top), true);
        context.LineTo(new Point(left + width, top + height / 2));
        context.LineTo(new Point(left, top + height));
        context.EndFigure(true);
        return geometry;
    }

    /// <summary>Topo do ícone, centralizado na linha do marcador, se a linha estiver visível.</summary>
    private double? Top(TestMarker marker)
    {
        if (marker.Line is not { } line || TextView is not { VisualLinesValid: true } view)
            return null;

        var visual = view.VisualLines.FirstOrDefault(candidate => candidate.FirstDocumentLine.LineNumber == line);
        if (visual is null)
            return null;

        return visual.VisualTop - view.VerticalOffset + Math.Max(0, (visual.Height - Size) / 2);
    }

    private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();
}