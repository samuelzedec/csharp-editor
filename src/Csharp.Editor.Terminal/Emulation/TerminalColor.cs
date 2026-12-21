namespace Csharp.Editor.Terminal.Emulation;

/// <summary>Tipo de cor de uma célula: a padrão do tema, uma da paleta de 256 ou RGB (truecolor).</summary>
public enum TerminalColorKind : byte
{
    Default,
    Indexed,
    Rgb,
}

/// <summary>Cor de frente ou de fundo de uma célula, num único <see cref="uint"/> (tipo nos 8 bits altos).</summary>
public readonly record struct TerminalColor
{
    private readonly uint _value;

    private TerminalColor(uint value) => _value = value;

    public static TerminalColor Default => default;

    public TerminalColorKind Kind => (TerminalColorKind)(_value >> 24);

    /// <summary>Índice na paleta (0–255), quando <see cref="Kind"/> é <see cref="TerminalColorKind.Indexed"/>.</summary>
    public byte Index => (byte)_value;

    /// <summary>RGB em 24 bits (<c>0xRRGGBB</c>), quando <see cref="Kind"/> é <see cref="TerminalColorKind.Rgb"/>.</summary>
    public int Rgb => (int)(_value & 0xFFFFFF);

    public static TerminalColor Indexed(int index) => new(((uint)TerminalColorKind.Indexed << 24) | (byte)index);

    public static TerminalColor FromRgb(int red, int green, int blue) =>
        new(((uint)TerminalColorKind.Rgb << 24) | ((uint)(byte)red << 16) | ((uint)(byte)green << 8) | (byte)blue);

    public override string ToString() => Kind switch
    {
        TerminalColorKind.Indexed => $"#{Index}",
        TerminalColorKind.Rgb => $"rgb({Rgb >> 16},{(Rgb >> 8) & 0xFF},{Rgb & 0xFF})",
        _ => "padrão",
    };
}

/// <summary>Estilos SGR de uma célula.</summary>
[Flags]
public enum CellStyle : ushort
{
    None = 0,
    Bold = 1,
    Faint = 2,
    Italic = 4,
    Underline = 8,
    Blink = 16,
    Inverse = 32,
    Hidden = 64,
    Strikethrough = 128,
}

/// <summary>
/// Uma célula da grade. <see cref="Rune"/> 0 é célula vazia (desenhada como espaço). Caractere largo
/// ocupa duas células: a primeira com <see cref="Width"/> 2 e a seguinte com <see cref="Width"/> 0.
/// Marcas combinantes (acentos soltos) ficam em <see cref="Combining"/>.
/// </summary>
public readonly record struct TerminalCell(
    int Rune,
    byte Width,
    TerminalColor Foreground,
    TerminalColor Background,
    CellStyle Style,
    string? Combining = null)
{
    public static TerminalCell Empty => new(0, 1, default, default, CellStyle.None);

    public bool IsContinuation => Width == 0;

    /// <summary>Texto da célula (vazio para a continuação de um caractere largo).</summary>
    public string Text => IsContinuation ? string.Empty
        : Rune == 0 ? " "
        : Combining is null ? char.ConvertFromUtf32(Rune) : char.ConvertFromUtf32(Rune) + Combining;

    /// <summary>Célula em branco com o fundo atual (apagar usa a cor de fundo corrente, como o xterm).</summary>
    public static TerminalCell Blank(TerminalColor background) => new(0, 1, default, background, CellStyle.None);
}