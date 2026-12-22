using Avalonia;
using Avalonia.Controls;

namespace Csharp.Editor.App.Features.Claude;

/// <summary>
/// Abas lado a lado com a mesma largura, até <see cref="MaxTabWidth"/>. Quando não cabem, todas encolhem por
/// igual, como num navegador: nenhuma some para fora da faixa.
/// </summary>
internal sealed class ClaudeTabsPanel : Panel
{
    public static readonly StyledProperty<double> MaxTabWidthProperty =
        AvaloniaProperty.Register<ClaudeTabsPanel, double>(nameof(MaxTabWidth), 180);

    public static readonly StyledProperty<double> MinTabWidthProperty =
        AvaloniaProperty.Register<ClaudeTabsPanel, double>(nameof(MinTabWidth), 56);

    public double MaxTabWidth
    {
        get => GetValue(MaxTabWidthProperty);
        set => SetValue(MaxTabWidthProperty, value);
    }

    public double MinTabWidth
    {
        get => GetValue(MinTabWidthProperty);
        set => SetValue(MinTabWidthProperty, value);
    }

    private double TabWidth(double available) =>
        Children.Count == 0 ? 0 : Math.Clamp(double.IsInfinity(available) ? MaxTabWidth : available / Children.Count, MinTabWidth, MaxTabWidth);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = TabWidth(availableSize.Width);
        var height = 0.0;
        foreach (var child in Children)
        {
            child.Measure(new Size(width, availableSize.Height));
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(width * Children.Count, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = TabWidth(finalSize.Width);
        var x = 0.0;
        foreach (var child in Children)
        {
            child.Arrange(new Rect(x, 0, width, finalSize.Height));
            x += width;
        }

        return finalSize;
    }
}