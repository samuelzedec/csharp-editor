using Avalonia.Input;

using Csharp.Editor.Core.Common;

namespace Csharp.Editor.App.Features.Commands;

/// <summary>Uma tecla com modificadores. Um atalho é uma sequência (acorde) de um ou mais.</summary>
internal readonly record struct KeyStroke(Key Key, KeyModifiers Modifiers)
{
    /// <summary>Shift duas vezes: tecla especial, reconhecida só pelo <see cref="DoubleShiftDetector"/>.</summary>
    public static readonly KeyStroke DoubleShift = new(Key.LeftShift, KeyModifiers.None);

    private static readonly Dictionary<string, Key> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        [","] = Key.OemComma,
        ["Comma"] = Key.OemComma,
        ["."] = Key.OemPeriod,
        ["Period"] = Key.OemPeriod,
        ["/"] = Key.OemQuestion,
        ["Slash"] = Key.OemQuestion,
        ["Backspace"] = Key.Back,
        [";"] = Key.OemSemicolon,
        ["-"] = Key.OemMinus,
        ["Minus"] = Key.OemMinus,
        ["="] = Key.OemPlus,
        ["Plus"] = Key.OemPlus,
        ["["] = Key.OemOpenBrackets,
        ["]"] = Key.OemCloseBrackets,
        ["`"] = Key.OemTilde,
        ["\\"] = Key.OemPipe,
        ["Backslash"] = Key.OemPipe,
        ["Esc"] = Key.Escape,
        ["Del"] = Key.Delete,
        ["Return"] = Key.Enter,
        ["Up"] = Key.Up,
        ["Down"] = Key.Down,
        ["Left"] = Key.Left,
        ["Right"] = Key.Right,
    };

    /// <summary>
    /// Lê um atalho como <c>Mod+Shift+K</c> ou o acorde <c>Mod+K Mod+S</c>. <c>Mod</c> vira Cmd no
    /// macOS e Ctrl nos demais; <c>Ctrl</c>, <c>Alt</c>, <c>Shift</c> e <c>Cmd</c>/<c>Meta</c> são literais.
    /// </summary>
    public static Result<IReadOnlyList<KeyStroke>> ParseSequence(string text, bool isMacOS)
    {
        var strokes = new List<KeyStroke>();
        foreach (var part in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var parsed = Parse(part, isMacOS);
            if (parsed.IsFailure)
                return parsed.Error;

            strokes.Add(parsed.Value);
        }

        if (strokes.Count == 0)
            return Error.Validation("Atalho vazio.", "keymap_empty_gesture");

        return Result<IReadOnlyList<KeyStroke>>.Success(strokes);
    }

    public static Result<KeyStroke> Parse(string text, bool isMacOS)
    {
        var tokens = text.Length > 1 && text.EndsWith("++", StringComparison.Ordinal)
            ? [.. text[..^2].Split('+', StringSplitOptions.RemoveEmptyEntries), "+"]
            : text.Split('+', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
            return Error.Validation("Atalho vazio.", "keymap_empty_gesture");

        var modifiers = KeyModifiers.None;
        foreach (var token in tokens[..^1])
        {
            KeyModifiers? modifier = token.ToLowerInvariant() switch
            {
                "mod" => isMacOS ? KeyModifiers.Meta : KeyModifiers.Control,
                "ctrl" or "control" => KeyModifiers.Control,
                "alt" or "option" or "opt" => KeyModifiers.Alt,
                "shift" => KeyModifiers.Shift,
                "cmd" or "meta" or "win" or "super" => KeyModifiers.Meta,
                _ => null,
            };

            if (modifier is null)
                return Error.Validation($"Modificador desconhecido '{token}' em '{text}'.", "keymap_invalid_modifier");

            modifiers |= modifier.Value;
        }

        var keyToken = tokens[^1];
        if (keyToken.Equals("DoubleShift", StringComparison.OrdinalIgnoreCase))
        {
            return modifiers == KeyModifiers.None
                ? DoubleShift
                : Error.Validation($"DoubleShift não aceita modificador em '{text}'.", "keymap_invalid_modifier");
        }

        if (Aliases.TryGetValue(keyToken, out var alias))
            return new KeyStroke(alias, modifiers);

        if (keyToken.Length == 1 && char.IsAsciiDigit(keyToken[0]))
            return new KeyStroke(Key.D0 + (keyToken[0] - '0'), modifiers);

        if (Enum.TryParse<Key>(keyToken, ignoreCase: true, out var key) && !int.TryParse(keyToken, out _))
            return new KeyStroke(key, modifiers);

        return Error.Validation($"Tecla desconhecida '{keyToken}' em '{text}'.", "keymap_invalid_key");
    }

    /// <summary>
    /// Texto que o <c>keymap.json</c> lê de volta: <c>Mod</c> no lugar de Cmd (macOS) ou Ctrl (demais),
    /// modificadores na ordem Mod, Ctrl, Cmd, Shift, Alt.
    /// </summary>
    public string ToKeymapText(bool isMacOS)
    {
        if (this == DoubleShift)
            return "DoubleShift";

        var modifiers = new List<string>();
        var mod = isMacOS ? KeyModifiers.Meta : KeyModifiers.Control;
        if (Modifiers.HasFlag(mod))
            modifiers.Add("Mod");
        if (Modifiers.HasFlag(KeyModifiers.Control) && mod != KeyModifiers.Control)
            modifiers.Add("Ctrl");
        if (Modifiers.HasFlag(KeyModifiers.Meta) && mod != KeyModifiers.Meta)
            modifiers.Add("Cmd");
        if (Modifiers.HasFlag(KeyModifiers.Shift))
            modifiers.Add("Shift");
        if (Modifiers.HasFlag(KeyModifiers.Alt))
            modifiers.Add("Alt");

        var key = Key switch
        {
            Key.OemComma => ",",
            Key.OemPeriod => ".",
            Key.OemQuestion => "/",
            Key.OemSemicolon => ";",
            Key.OemMinus => "-",
            Key.OemPlus => "=",
            Key.OemOpenBrackets => "[",
            Key.OemCloseBrackets => "]",
            Key.OemTilde => "`",
            Key.OemPipe => "\\",
            Key.Back => "Backspace",
            Key.Escape => "Esc",
            >= Key.D0 and <= Key.D9 => ((char)('0' + (Key - Key.D0))).ToString(),
            _ => Key.ToString(),
        };

        return string.Join('+', modifiers.Append(key));
    }

    /// <summary>Acorde inteiro no formato do <c>keymap.json</c> (teclas separadas por espaço).</summary>
    public static string ToKeymapText(IEnumerable<KeyStroke> strokes, bool isMacOS) => string.Join(' ', strokes.Select(stroke => stroke.ToKeymapText(isMacOS)));

    /// <summary>Acorde inteiro para exibir.</summary>
    public static string ToDisplayString(IEnumerable<KeyStroke> strokes, bool isMacOS) => string.Join(' ', strokes.Select(stroke => stroke.ToDisplayString(isMacOS)));

    /// <summary>Tecla que é só modificador (não forma atalho sozinha).</summary>
    public static bool IsModifierKey(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin;

    /// <summary>Texto curto para tooltips e menus (ex.: <c>⌘⇧O</c> no macOS, <c>Ctrl+Shift+O</c> nos demais).</summary>
    public string ToDisplayString(bool isMacOS)
    {
        if (this == DoubleShift)
            return isMacOS ? "⇧⇧" : "Shift Shift";

        var key = Key switch
        {
            Key.OemComma => ",",
            Key.OemPeriod => ".",
            Key.OemQuestion => "/",
            Key.OemMinus => "-",
            Key.OemPlus => "=",
            Key.OemPipe => "\\",
            >= Key.D0 and <= Key.D9 => ((char)('0' + (Key - Key.D0))).ToString(),
            Key.Back => isMacOS ? "⌫" : "Backspace",
            _ => Key.ToString(),
        };

        if (isMacOS)
        {
            var mac = string.Concat(
                Modifiers.HasFlag(KeyModifiers.Control) ? "⌃" : string.Empty,
                Modifiers.HasFlag(KeyModifiers.Alt) ? "⌥" : string.Empty,
                Modifiers.HasFlag(KeyModifiers.Shift) ? "⇧" : string.Empty,
                Modifiers.HasFlag(KeyModifiers.Meta) ? "⌘" : string.Empty);
            return mac + key;
        }

        var parts = new List<string>(4);
        if (Modifiers.HasFlag(KeyModifiers.Control))
            parts.Add("Ctrl");
        if (Modifiers.HasFlag(KeyModifiers.Alt))
            parts.Add("Alt");
        if (Modifiers.HasFlag(KeyModifiers.Shift))
            parts.Add("Shift");
        if (Modifiers.HasFlag(KeyModifiers.Meta))
            parts.Add("Win");
        parts.Add(key);
        return string.Join('+', parts);
    }
}