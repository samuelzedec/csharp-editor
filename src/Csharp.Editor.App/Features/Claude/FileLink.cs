using System.Globalization;
using System.Text.RegularExpressions;

using Csharp.Editor.Core.Text;

namespace Csharp.Editor.App.Features.Claude;

/// <summary>Referência a um arquivo escrita pelo Claude: <c>src/Order.cs:12</c> ou <c>src/Order.cs#L12</c>.</summary>
internal readonly partial record struct FileLink(string Path, TextPosition? Position)
{
    public static FileLink? Parse(string text, string root)
    {
        if (Pattern().Match(Uri.UnescapeDataString(text)) is not { Success: true } match)
            return null;

        var path = match.Groups["path"].Value;
        if (path.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            path = new Uri(path).LocalPath;

        TextPosition? position = int.TryParse(match.Groups["line"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var line) && line > 0
            ? new TextPosition(line - 1, 0)
            : null;
        return new FileLink(System.IO.Path.GetFullPath(path, root), position);
    }

    [GeneratedRegex(@"^(?<path>.+?)(?:(?::|\#L)(?<line>\d+).*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}