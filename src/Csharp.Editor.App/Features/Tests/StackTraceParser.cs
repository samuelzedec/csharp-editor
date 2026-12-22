using System.Text.RegularExpressions;

namespace Csharp.Editor.App.Features.Tests;

/// <summary>Uma linha do stack trace; com arquivo e linha (a partir de 1) quando dá para abrir no editor.</summary>
internal sealed record StackFrameLine(string Text, string? FilePath, int Line)
{
    public bool IsLink => FilePath is not null;
}

internal static partial class StackTraceParser
{
    /// <summary>
    /// Separa o stack trace em linhas e reconhece <c>at Tipo.Metodo() in /caminho/Arquivo.cs:line 12</c>
    /// (e a forma em pt-br, <c>em … na … :linha 12</c>). Só caminhos absolutos viram link.
    /// </summary>
    public static IReadOnlyList<StackFrameLine> Parse(string? stackTrace)
    {
        if (string.IsNullOrWhiteSpace(stackTrace))
            return [];

        List<StackFrameLine> lines = [];
        foreach (var raw in stackTrace.Split('\n'))
        {
            var text = raw.TrimEnd('\r');
            if (text.Length == 0)
                continue;

            var match = FrameLocation().Match(text);
            if (match.Success && int.TryParse(match.Groups["line"].ValueSpan, out var line) && line > 0 && Path.IsPathRooted(match.Groups["path"].Value))
                lines.Add(new StackFrameLine(text, match.Groups["path"].Value, line));
            else
                lines.Add(new StackFrameLine(text, null, 0));
        }

        return lines;
    }

    [GeneratedRegex(@"\s(?:in|na)\s+(?<path>.+?):(?:line|linha)\s+(?<line>\d+)\s*$")]
    private static partial Regex FrameLocation();
}