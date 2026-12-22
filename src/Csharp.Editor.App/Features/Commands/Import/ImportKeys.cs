namespace Csharp.Editor.App.Features.Commands.Import;

/// <summary>Monta teclas importadas na nossa sintaxe, com os modificadores sempre na mesma ordem.</summary>
internal static class ImportKeys
{
    private static readonly string[] Order = ["Ctrl", "Cmd", "Shift", "Alt"];

    /// <summary>Junta modificadores já traduzidos (<c>Ctrl</c>, <c>Alt</c>, <c>Shift</c>, <c>Cmd</c>; outros ficam como vieram) e a tecla.</summary>
    public static string Stroke(IEnumerable<string> modifiers, string key)
    {
        var known = modifiers.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ordered = Order.Where(known.Contains).Concat(known.Where(modifier => !Order.Contains(modifier, StringComparer.OrdinalIgnoreCase)));
        var name = key.Length > 0 && char.IsAsciiLetterLower(key[0]) ? char.ToUpperInvariant(key[0]) + key[1..] : key;
        return string.Join('+', ordered.Append(name));
    }

    /// <summary>Troca <c>Ctrl</c> por <c>Cmd</c> em cada tecla do acorde (keymap de Windows/Linux usado no macOS).</summary>
    public static string CtrlToCmd(string sequence) => string.Join(
        ' ',
        sequence.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(stroke =>
        {
            var tokens = stroke.Split('+');
            var modifiers = tokens[..^1].Select(token => token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ? "Cmd" : token);
            return Stroke(modifiers, tokens[^1]);
        }));
}