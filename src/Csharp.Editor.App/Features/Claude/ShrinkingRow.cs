using Avalonia;
using Avalonia.Controls;

namespace Csharp.Editor.App.Features.Claude;

/// <summary>
/// Itens lado a lado no tamanho natural. Quando não cabem, os mais largos encolhem primeiro até todos caberem,
/// e o texto deles corta com reticências: nada passa por baixo do vizinho.
/// </summary>
internal sealed class ShrinkingRow : Panel
{
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<ShrinkingRow, double>(nameof(Spacing));

    static ShrinkingRow() => AffectsMeasure<ShrinkingRow>(SpacingProperty);

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    private double[] _widths = [];

    /// <summary>Largura que os itens pediriam sem encolher, da última medida.</summary>
    public double NaturalWidth { get; private set; }

    /// <summary>A largura natural mudou (um rótulo trocou, um item apareceu).</summary>
    public event Action? NaturalWidthChanged;

    protected override Size MeasureOverride(Size availableSize)
    {
        var visible = Children.Where(child => child.IsVisible).ToList();
        var natural = new List<double>(visible.Count);
        foreach (var child in visible)
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            natural.Add(child.DesiredSize.Width);
        }

        var gaps = Spacing * Math.Max(0, visible.Count - 1);
        var total = natural.Sum() + gaps;
        if (total != NaturalWidth)
        {
            NaturalWidth = total;
            NaturalWidthChanged?.Invoke();
        }

        var room = Math.Max(0, availableSize.Width - gaps);
        var cap = Cap(natural, room);
        _widths = [.. natural.Select(width => Math.Min(width, cap))];

        var height = 0d;
        for (var index = 0; index < visible.Count; index++)
        {
            visible[index].Measure(new Size(_widths[index], availableSize.Height));
            height = Math.Max(height, visible[index].DesiredSize.Height);
        }

        return new Size(_widths.Sum() + (Spacing * Math.Max(0, visible.Count - 1)), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var x = 0d;
        var index = 0;
        foreach (var child in Children.Where(child => child.IsVisible))
        {
            var width = index < _widths.Length ? _widths[index] : child.DesiredSize.Width;
            child.Arrange(new Rect(x, 0, width, finalSize.Height));
            x += width + Spacing;
            index++;
        }

        return finalSize;
    }

    /// <summary>
    /// Maior largura que, aplicada como teto a todos, faz o conjunto caber em <paramref name="room"/>. Sem
    /// necessidade de encolher, não há teto.
    /// </summary>
    internal static double Cap(IReadOnlyList<double> widths, double room)
    {
        if (widths.Sum() <= room)
            return double.PositiveInfinity;

        var sorted = widths.Order().ToList();
        var used = 0d;
        for (var index = 0; index < sorted.Count; index++)
        {
            var remaining = sorted.Count - index;
            var share = (room - used) / remaining;
            if (sorted[index] > share)
                return Math.Max(0, share);

            used += sorted[index];
        }

        return double.PositiveInfinity;
    }
}