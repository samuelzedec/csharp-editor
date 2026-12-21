using System.Text;

namespace Csharp.Editor.Terminal.Input;

/// <summary>Teclas especiais que o terminal traduz em sequências.</summary>
public enum TerminalKey
{
    Enter,
    Tab,
    Backspace,
    Escape,
    Up,
    Down,
    Right,
    Left,
    Home,
    End,
    Insert,
    Delete,
    PageUp,
    PageDown,
    F1,
    F2,
    F3,
    F4,
    F5,
    F6,
    F7,
    F8,
    F9,
    F10,
    F11,
    F12,
}

[Flags]
public enum TerminalModifiers
{
    None = 0,
    Shift = 1,
    Alt = 2,
    Control = 4,
}

/// <summary>Teclado → bytes no padrão do xterm (independente de UI).</summary>
public static class TerminalKeyEncoder
{
    /// <param name="applicationCursor">DECCKM ligado: setas e Home/End sem modificador saem como <c>ESC O x</c>.</param>
    public static byte[] Encode(TerminalKey key, TerminalModifiers modifiers, bool applicationCursor)
    {
        var parameter = 1 + ((modifiers & TerminalModifiers.Shift) != 0 ? 1 : 0) + ((modifiers & TerminalModifiers.Alt) != 0 ? 2 : 0) + ((modifiers & TerminalModifiers.Control) != 0 ? 4 : 0);
        var alt = (modifiers & TerminalModifiers.Alt) != 0;
        string text = key switch
        {
            TerminalKey.Enter => alt ? "\x1b\r" : "\r",
            TerminalKey.Tab => (modifiers & TerminalModifiers.Shift) != 0 ? "\x1b[Z" : "\t",
            TerminalKey.Backspace => (modifiers & TerminalModifiers.Control) != 0 ? "\b" : alt ? "\x1b\x7f" : "\x7f",
            TerminalKey.Escape => "\x1b",
            TerminalKey.Up => Cursor('A', parameter, applicationCursor),
            TerminalKey.Down => Cursor('B', parameter, applicationCursor),
            TerminalKey.Right => Cursor('C', parameter, applicationCursor),
            TerminalKey.Left => Cursor('D', parameter, applicationCursor),
            TerminalKey.Home => Cursor('H', parameter, applicationCursor),
            TerminalKey.End => Cursor('F', parameter, applicationCursor),
            TerminalKey.Insert => Tilde(2, parameter),
            TerminalKey.Delete => Tilde(3, parameter),
            TerminalKey.PageUp => Tilde(5, parameter),
            TerminalKey.PageDown => Tilde(6, parameter),
            TerminalKey.F1 => Function('P', parameter),
            TerminalKey.F2 => Function('Q', parameter),
            TerminalKey.F3 => Function('R', parameter),
            TerminalKey.F4 => Function('S', parameter),
            TerminalKey.F5 => Tilde(15, parameter),
            TerminalKey.F6 => Tilde(17, parameter),
            TerminalKey.F7 => Tilde(18, parameter),
            TerminalKey.F8 => Tilde(19, parameter),
            TerminalKey.F9 => Tilde(20, parameter),
            TerminalKey.F10 => Tilde(21, parameter),
            TerminalKey.F11 => Tilde(23, parameter),
            TerminalKey.F12 => Tilde(24, parameter),
            _ => string.Empty,
        };
        return Encoding.ASCII.GetBytes(text);
    }

    /// <summary>
    /// Texto digitado. Com Ctrl, letras e <c>@[\]^_</c> viram o controle correspondente (Ctrl+C = 0x03);
    /// com Alt, o texto vem prefixado por ESC.
    /// </summary>
    public static byte[] EncodeText(string text, TerminalModifiers modifiers)
    {
        if (text.Length == 0)
            return [];

        if ((modifiers & TerminalModifiers.Control) != 0 && text.Length == 1 && ControlCode(text[0]) is { } control)
            text = ((char)control).ToString();

        var bytes = Encoding.UTF8.GetBytes(text);
        return (modifiers & TerminalModifiers.Alt) != 0 ? [0x1B, .. bytes] : bytes;
    }

    /// <summary>Colar: quebras de linha viram CR; com bracketed paste, o texto vai entre <c>ESC[200~</c> e <c>ESC[201~</c>.</summary>
    public static byte[] EncodePaste(string text, bool bracketed)
    {
        text = text.Replace("\r\n", "\r", StringComparison.Ordinal).Replace('\n', '\r');
        if (!bracketed)
            return Encoding.UTF8.GetBytes(text);

        text = text.Replace("\x1b[201~", string.Empty, StringComparison.Ordinal);
        return Encoding.UTF8.GetBytes($"\x1b[200~{text}\x1b[201~");
    }

    private static int? ControlCode(char c) => c switch
    {
        >= 'a' and <= 'z' => c - 'a' + 1,
        >= '@' and <= '_' => c - '@',
        ' ' => 0,
        '?' => 0x7F,
        '2' => 0,
        >= '3' and <= '7' => c - '3' + 0x1B,
        '8' => 0x7F,
        _ => null,
    };

    private static string Cursor(char final, int parameter, bool applicationCursor) =>
        parameter > 1 ? $"\x1b[1;{parameter}{final}" : applicationCursor ? $"\x1bO{final}" : $"\x1b[{final}";

    private static string Tilde(int code, int parameter) => parameter > 1 ? $"\x1b[{code};{parameter}~" : $"\x1b[{code}~";

    private static string Function(char final, int parameter) => parameter > 1 ? $"\x1b[1;{parameter}{final}" : $"\x1bO{final}";
}