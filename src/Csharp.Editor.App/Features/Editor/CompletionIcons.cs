using System.Globalization;

using Avalonia;
using Avalonia.Media;

using Csharp.Editor.Core.Language;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>Letra e cor do ícone de um tipo de item; as cores são as do tema de código (tipos, membros…).</summary>
internal readonly record struct CompletionBadge(string Letter, string Color);

/// <summary>
/// Ícones da completion no estilo do Rider: quadrado arredondado com a letra do tipo de símbolo,
/// desenhados em vetor (sem arquivos), com as cores do tema. Um por tipo, em cache.
/// </summary>
internal static class CompletionIcons
{
    private const string Types = "#84BFF9";
    private const string Functions = "#EBC88D";
    private const string Members = "#AF9CFF";
    private const string Keywords = "#7ECBC7";
    private const string Snippets = "#DE91D7";
    private const string Plain = "#9DA0A6";

    private static readonly Dictionary<CompletionKind, IImage> Cache = [];

    public static CompletionBadge BadgeFor(CompletionKind kind) => kind switch
    {
        CompletionKind.Class => new("C", Types),
        CompletionKind.Struct => new("S", Types),
        CompletionKind.Interface => new("I", Types),
        CompletionKind.Enum => new("E", Types),
        CompletionKind.TypeParameter => new("T", Types),
        CompletionKind.Module => new("N", Types),
        CompletionKind.Method or CompletionKind.Function or CompletionKind.Constructor => new("M", Functions),
        CompletionKind.Operator => new("O", Functions),
        CompletionKind.Constant => new("K", Functions),
        CompletionKind.Property => new("P", Members),
        CompletionKind.Field => new("F", Members),
        CompletionKind.EnumMember => new("e", Members),
        CompletionKind.Event => new("Ev", Members),
        CompletionKind.Variable or CompletionKind.Value => new("V", Plain),
        CompletionKind.Keyword => new("k", Keywords),
        CompletionKind.Snippet => new("{}", Snippets),
        _ => new("·", Plain),
    };

    /// <summary>Na UI thread (o popup de completion).</summary>
    public static IImage For(CompletionKind kind)
    {
        if (!Cache.TryGetValue(kind, out var image))
            Cache[kind] = image = Draw(BadgeFor(kind));

        return image;
    }

    private static DrawingImage Draw(CompletionBadge badge)
    {
        const double size = 16;
        var color = Color.Parse(badge.Color);
        var background = new GeometryDrawing
        {
            Brush = new SolidColorBrush(color, 0.18),
            Geometry = new RectangleGeometry(new Rect(0, 0, size, size), 3, 3),
        };

        var text = new FormattedText(
            badge.Letter,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold),
            badge.Letter.Length > 1 ? 8 : 10,
            null);
        var origin = new Point((size - text.Width) / 2, (size - text.Height) / 2);
        var letter = new GeometryDrawing { Brush = new SolidColorBrush(color), Geometry = text.BuildGeometry(origin) };

        return new DrawingImage(new DrawingGroup { Children = { background, letter } });
    }
}