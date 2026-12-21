using System.Text;

namespace Csharp.Editor.Core.Language;

/// <summary>
/// Conversão simples de Markdown para texto puro, suficiente para tooltips de hover.
/// </summary>
public static class MarkdownText
{
    public static string ToPlainText(string markdown)
    {
        var builder = new StringBuilder(markdown.Length);
        var inCode = false;
        foreach (var rawLine in markdown.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = rawLine.TrimEnd();
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                inCode = !inCode;
                continue;
            }

            if (inCode)
            {
                AppendLine(builder, line);
                continue;
            }

            if (IsHorizontalRule(line))
            {
                AppendLine(builder, string.Empty);
                continue;
            }

            AppendLine(builder, StripInline(line.TrimStart('#', ' ')));
        }

        return CollapseBlankLines(builder.ToString()).Trim();
    }

    private static bool IsHorizontalRule(string line) =>
        line.Length >= 3 && line.All(c => c is '-' or '*' or '_');

    private static void AppendLine(StringBuilder builder, string line) => builder.Append(line).Append('\n');

    private static string StripInline(string line)
    {
        var builder = new StringBuilder(line.Length);
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            switch (c)
            {
                case '\\' when i + 1 < line.Length && IsEscapable(line[i + 1]):
                    builder.Append(line[++i]);
                    break;
                case '`' or '*':
                    break;
                case '_' when IsEmphasisUnderscore(line, i):
                    break;
                case '[' when TryReadLink(line, i, out var text, out var end):
                    builder.Append(StripInline(text));
                    i = end;
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        return builder.ToString().Replace("&nbsp;", " ", StringComparison.Ordinal);
    }

    private static bool IsEscapable(char c) => c is '\\' or '`' or '*' or '_' or '[' or ']' or '(' or ')' or '#' or '<' or '>' or '.' or '!' or '-' or '+' or '{' or '}';

    private static bool IsEmphasisUnderscore(string line, int index)
    {
        var before = index > 0 && char.IsLetterOrDigit(line[index - 1]);
        var after = index + 1 < line.Length && char.IsLetterOrDigit(line[index + 1]);
        return !(before && after);
    }

    private static bool TryReadLink(string line, int start, out string text, out int end)
    {
        (text, end) = (string.Empty, start);
        var closeText = line.IndexOf(']', start + 1);
        if (closeText < 0 || closeText + 1 >= line.Length || line[closeText + 1] != '(')
            return false;

        var closeUrl = line.IndexOf(')', closeText + 2);
        if (closeUrl < 0)
            return false;

        (text, end) = (line[(start + 1)..closeText], closeUrl);
        return true;
    }

    private static string CollapseBlankLines(string text)
    {
        var builder = new StringBuilder(text.Length);
        var blankRun = 0;
        foreach (var line in text.Split('\n'))
        {
            blankRun = line.Length == 0 ? blankRun + 1 : 0;
            if (blankRun <= 1)
                AppendLine(builder, line);
        }

        return builder.ToString();
    }
}