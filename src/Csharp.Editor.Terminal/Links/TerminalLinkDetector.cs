using System.Text.RegularExpressions;

using Csharp.Editor.Terminal.Emulation;

namespace Csharp.Editor.Terminal.Links;

public enum TerminalLinkKind
{
    File,
    Url,
}

/// <summary>
/// Link achado na saída: um arquivo (com linha e coluna a partir de 1, quando vieram) ou uma URL.
/// <see cref="Start"/> e <see cref="End"/> são as células do texto do link, as duas inclusive.
/// </summary>
public sealed record TerminalLink(TerminalLinkKind Kind, string Target, int? Line, int? Column, TerminalPosition Start, TerminalPosition End);

/// <summary>Trecho de texto reconhecido como link: posição e tamanho em caracteres da linha lógica.</summary>
public readonly record struct TerminalLinkMatch(int Index, int Length, TerminalLinkKind Kind, string Target, int? Line, int? Column);

/// <summary>
/// Acha links numa linha de texto: URLs <c>http(s)</c>, erros no formato do compilador
/// (<c>Arquivo.cs(12,5)</c>) e <c>caminho:linha[:coluna]</c>. Só sintaxe: se o arquivo existe,
/// quem decide é quem abre.
/// </summary>
public static partial class TerminalLinkDetector
{
    private const string PathPattern = @"(?<path>(?:[A-Za-z]:)?[^\s""'`()<>|:*?\[\]{}]*[^\s""'`()<>|:*?\[\]{}.]\.[A-Za-z][A-Za-z0-9]*)";

    [GeneratedRegex(@"https?://[^\s<>""'`]+", RegexOptions.CultureInvariant)]
    private static partial Regex UrlRegex();

    [GeneratedRegex(PathPattern + @"\((?<line>\d+)(?:,(?<column>\d+))?(?:,\d+,\d+)?\)", RegexOptions.CultureInvariant)]
    private static partial Regex CompilerRegex();

    [GeneratedRegex(PathPattern + @":(?<line>\d+)(?::(?<column>\d+))?", RegexOptions.CultureInvariant)]
    private static partial Regex ColonRegex();

    public static IReadOnlyList<TerminalLinkMatch> Detect(string text)
    {
        var found = new List<TerminalLinkMatch>();
        foreach (Match match in UrlRegex().Matches(text))
        {
            var url = TrimUrl(match.Value);
            if (url.Length > "https://".Length)
                found.Add(new TerminalLinkMatch(match.Index, url.Length, TerminalLinkKind.Url, url, null, null));
        }

        AddFiles(found, CompilerRegex(), text);
        AddFiles(found, ColonRegex(), text);
        found.Sort((left, right) => left.Index.CompareTo(right.Index));
        return found;
    }

    /// <summary>O link da linha lógica que passa pela célula <paramref name="position"/>, se houver.</summary>
    public static TerminalLink? At(TerminalLogicalLine line, TerminalPosition position)
    {
        foreach (var match in Detect(line.Text))
        {
            var start = line.Positions[match.Index];
            var end = line.Positions[match.Index + match.Length - 1];
            if (position >= start && position <= end)
                return new TerminalLink(match.Kind, match.Target, match.Line, match.Column, start, end);
        }

        return null;
    }

    private static void AddFiles(List<TerminalLinkMatch> found, Regex regex, string text)
    {
        foreach (Match match in regex.Matches(text))
        {
            if (found.Any(other => match.Index < other.Index + other.Length && other.Index < match.Index + match.Length))
                continue;

            var column = match.Groups["column"];
            found.Add(new TerminalLinkMatch(
                match.Index,
                match.Length,
                TerminalLinkKind.File,
                match.Groups["path"].Value,
                Number(match.Groups["line"].Value),
                column.Success ? Number(column.Value) : null));
        }
    }

    private static int? Number(string digits) => int.TryParse(digits, out var value) ? value : null;

    /// <summary>Pontuação no fim de uma frase não faz parte da URL; parêntese só se estiver aberto nela.</summary>
    private static string TrimUrl(string url)
    {
        while (url.Length > 0)
        {
            var last = url[^1];
            if (last is '.' or ',' or ';' or ':' or '!' or '?' or ']' or '}')
            {
                url = url[..^1];
                continue;
            }

            if (last == ')' && url.Count(c => c == '(') < url.Count(c => c == ')'))
            {
                url = url[..^1];
                continue;
            }

            break;
        }

        return url;
    }
}