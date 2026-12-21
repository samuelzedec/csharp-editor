using Avalonia.Media;
using Avalonia.Media.Immutable;

using Csharp.Editor.Terminal.Emulation;

namespace Csharp.Editor.App.Features.Terminal;

/// <summary>
/// Cores do terminal no tema Fleet Dark: as 16 ANSI combinam com o editor; de 16 a 255, o cubo 6×6×6
/// e a escala de cinza padrão do xterm.
/// </summary>
internal sealed class TerminalPalette
{
    private static readonly uint[] Ansi =
    [
        0xFF2A2C31, 0xFFE5666A, 0xFF8FC48F, 0xFFD9B36C, 0xFF6EA6F7, 0xFFAF9CFF, 0xFF7ECBC7, 0xFFD4D6DB,
        0xFF5C6370, 0xFFFF8A8D, 0xFFA8DBA8, 0xFFEBC88D, 0xFF84BFF9, 0xFFDE91D7, 0xFF9BE3DE, 0xFFFFFFFF,
    ];

    private readonly IImmutableSolidColorBrush[] _indexed = new IImmutableSolidColorBrush[256];
    private readonly Dictionary<int, IImmutableSolidColorBrush> _rgb = [];

    public static TerminalPalette Default { get; } = new();

    private TerminalPalette()
    {
        for (var i = 0; i < 256; i++)
            _indexed[i] = new ImmutableSolidColorBrush(IndexedColor(i));
    }

    public IImmutableSolidColorBrush Foreground { get; } = new ImmutableSolidColorBrush(Color.FromUInt32(0xFFD4D6DB));

    public IImmutableSolidColorBrush Background { get; } = new ImmutableSolidColorBrush(Color.FromUInt32(0xFF181818));

    public IImmutableSolidColorBrush Cursor { get; } = new ImmutableSolidColorBrush(Color.FromUInt32(0xFF6EA6F7));

    public IImmutableSolidColorBrush Selection { get; } = new ImmutableSolidColorBrush(Color.FromUInt32(0xFF2B3A55));

    public static Color IndexedColor(int index)
    {
        if (index < 16)
            return Color.FromUInt32(Ansi[index]);

        if (index < 232)
        {
            var value = index - 16;
            static byte Level(int step) => (byte)(step == 0 ? 0 : 55 + (step * 40));
            return Color.FromRgb(Level(value / 36), Level(value / 6 % 6), Level(value % 6));
        }

        var gray = (byte)(8 + ((index - 232) * 10));
        return Color.FromRgb(gray, gray, gray);
    }

    /// <summary>Pincel da cor; <paramref name="fallback"/> para a cor padrão. Negrito clareia as 8 primeiras, como no xterm.</summary>
    public IImmutableSolidColorBrush Brush(TerminalColor color, IImmutableSolidColorBrush fallback, bool bold = false) => color.Kind switch
    {
        TerminalColorKind.Indexed => _indexed[bold && color.Index < 8 ? color.Index + 8 : color.Index],
        TerminalColorKind.Rgb => RgbBrush(color.Rgb),
        _ => fallback,
    };

    private IImmutableSolidColorBrush RgbBrush(int rgb)
    {
        if (!_rgb.TryGetValue(rgb, out var brush))
        {
            if (_rgb.Count > 4096)
                _rgb.Clear();

            brush = new ImmutableSolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            _rgb[rgb] = brush;
        }

        return brush;
    }
}