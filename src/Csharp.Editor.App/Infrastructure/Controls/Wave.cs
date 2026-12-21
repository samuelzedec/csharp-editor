using Avalonia;
using Avalonia.Media;

namespace Csharp.Editor.App.Infrastructure.Controls;

/// <summary>Linha ondulada de diagnostic, a mesma no editor, no explorer e nas abas.</summary>
internal static class Wave
{
    public const double Step = 2;

    public static readonly IPen ErrorPen = new Pen(new SolidColorBrush(Color.Parse("#E5666A")), 1);

    /// <param name="baseline">Y da parte de baixo da onda.</param>
    public static void Draw(DrawingContext context, IPen pen, double left, double right, double baseline)
    {
        var geometry = new StreamGeometry();
        using (var stream = geometry.Open())
        {
            stream.BeginFigure(new Point(left, baseline), isFilled: false);
            var up = true;
            for (var x = left + Step; x <= right + Step; x += Step, up = !up)
                stream.LineTo(new Point(x, up ? baseline - Step : baseline));
        }

        context.DrawGeometry(null, pen, geometry);
    }
}