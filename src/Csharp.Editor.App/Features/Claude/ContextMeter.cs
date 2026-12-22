using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;

namespace Csharp.Editor.App.Features.Claude;

/// <summary>
/// Barra fina de ocupação: um trilho e o preenchimento proporcional a <see cref="Fraction"/>, que anda
/// suave quando o valor muda. Desenha centralizada na altura que recebe.
/// </summary>
internal sealed class ContextMeter : Control
{
    public static readonly StyledProperty<double> FractionProperty = AvaloniaProperty.Register<ContextMeter, double>(nameof(Fraction));

    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<ContextMeter, IBrush?>(nameof(Fill));

    public static readonly StyledProperty<IBrush?> TrackProperty = AvaloniaProperty.Register<ContextMeter, IBrush?>(nameof(Track));

    public static readonly StyledProperty<double> ThicknessProperty = AvaloniaProperty.Register<ContextMeter, double>(nameof(Thickness), 2);

    static ContextMeter() => AffectsRender<ContextMeter>(FractionProperty, FillProperty, TrackProperty, ThicknessProperty);

    public ContextMeter() =>
        Transitions = [new DoubleTransition { Property = FractionProperty, Duration = TimeSpan.FromMilliseconds(450), Easing = new CubicEaseOut() }];

    public double Fraction
    {
        get => GetValue(FractionProperty);
        set => SetValue(FractionProperty, value);
    }

    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public IBrush? Track
    {
        get => GetValue(TrackProperty);
        set => SetValue(TrackProperty, value);
    }

    public double Thickness
    {
        get => GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var height = Math.Min(Thickness, Bounds.Height);
        var top = (Bounds.Height - height) / 2;
        if (Track is { } track)
            context.DrawRectangle(track, null, new RoundedRect(new Rect(0, top, Bounds.Width, height), height / 2));

        var width = Bounds.Width * Math.Clamp(Fraction, 0, 1);
        if (Fill is { } fill && width > 0)
            context.DrawRectangle(fill, null, new RoundedRect(new Rect(0, top, Math.Max(width, height), height), height / 2));
    }
}