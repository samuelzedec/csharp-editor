using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Csharp.Editor.App.Infrastructure.Controls;

/// <summary>
/// Envolve um texto e desenha o sublinhado ondulado vermelho embaixo dele quando <see cref="HasError"/>
/// (nomes no explorer e títulos das abas). O <see cref="TextBlock"/> não tem decoração ondulada.
/// </summary>
internal sealed class ErrorUnderline : Decorator
{
    public static readonly StyledProperty<bool> HasErrorProperty =
        AvaloniaProperty.Register<ErrorUnderline, bool>(nameof(HasError));

    static ErrorUnderline()
    {
        AffectsRender<ErrorUnderline>(HasErrorProperty);
        PaddingProperty.OverrideDefaultValue<ErrorUnderline>(new Thickness(0, 0, 0, Wave.Step + 1));
    }

    public bool HasError
    {
        get => GetValue(HasErrorProperty);
        set => SetValue(HasErrorProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (HasError && Child is { } child)
            Wave.Draw(context, Wave.ErrorPen, child.Bounds.Left, child.Bounds.Right, Bounds.Height - 0.5);
    }
}