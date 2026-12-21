using System.Globalization;
using System.Text;

namespace Csharp.Editor.Terminal.Emulation;

/// <summary>Largura em células de um caractere (como o <c>wcwidth</c>): 0 combinante, 2 largo, 1 o resto.</summary>
internal static class CharWidth
{
    public static int Of(int rune)
    {
        if (rune < 0x300)
            return 1;

        if (rune is 0x200B or 0x200C or 0x200D or 0x2060 or 0xFEFF || (rune >= 0xFE00 && rune <= 0xFE0F))
            return 0;

        if (Rune.IsValid(rune))
        {
            var category = Rune.GetUnicodeCategory(new Rune(rune));
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format)
                return 0;
        }

        return IsWide(rune) ? 2 : 1;
    }

    private static bool IsWide(int rune) =>
        (rune >= 0x1100 && rune <= 0x115F)
        || rune is 0x2329 or 0x232A
        || (rune >= 0x231A && rune <= 0x231B)
        || (rune >= 0x23E9 && rune <= 0x23EC)
        || (rune >= 0x25FD && rune <= 0x25FE)
        || (rune >= 0x2614 && rune <= 0x2615)
        || (rune >= 0x2648 && rune <= 0x2653)
        || rune is 0x267F or 0x2693 or 0x26A1 or 0x26AA or 0x26AB or 0x26BD or 0x26BE or 0x26C4 or 0x26C5 or 0x26CE or 0x26D4 or 0x26EA or 0x26F2 or 0x26F3 or 0x26F5 or 0x26FA or 0x26FD or 0x2705 or 0x270A or 0x270B or 0x2728 or 0x274C or 0x274E or 0x2757 or 0x27B0 or 0x27BF or 0x2B50 or 0x2B55
        || (rune >= 0x2753 && rune <= 0x2755)
        || (rune >= 0x2795 && rune <= 0x2797)
        || (rune >= 0x2B1B && rune <= 0x2B1C)
        || (rune >= 0x2E80 && rune <= 0x303E)
        || (rune >= 0x3041 && rune <= 0x33FF)
        || (rune >= 0x3400 && rune <= 0x4DBF)
        || (rune >= 0x4E00 && rune <= 0x9FFF)
        || (rune >= 0xA000 && rune <= 0xA4CF)
        || (rune >= 0xA960 && rune <= 0xA97F)
        || (rune >= 0xAC00 && rune <= 0xD7A3)
        || (rune >= 0xF900 && rune <= 0xFAFF)
        || (rune >= 0xFE10 && rune <= 0xFE19)
        || (rune >= 0xFE30 && rune <= 0xFE6F)
        || (rune >= 0xFF00 && rune <= 0xFF60)
        || (rune >= 0xFFE0 && rune <= 0xFFE6)
        || (rune >= 0x1F004 && rune <= 0x1F0CF)
        || (rune >= 0x1F18E && rune <= 0x1F19A)
        || (rune >= 0x1F200 && rune <= 0x1F251)
        || (rune >= 0x1F300 && rune <= 0x1F64F)
        || (rune >= 0x1F680 && rune <= 0x1F6FF)
        || (rune >= 0x1F7E0 && rune <= 0x1F7EB)
        || (rune >= 0x1F90C && rune <= 0x1F9FF)
        || (rune >= 0x1FA70 && rune <= 0x1FAFF)
        || (rune >= 0x20000 && rune <= 0x3FFFD);
}