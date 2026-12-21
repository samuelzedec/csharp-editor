using System.Text;
using System.Text.RegularExpressions;

namespace Csharp.Editor.Protocol.Lsp.Files;

/// <summary>
/// Glob do LSP (<c>*</c>, <c>**</c>, <c>?</c>, <c>{a,b}</c>, <c>[...]</c>) contra caminhos relativos com
/// <c>/</c>. <c>**/</c> também casa com zero pastas (<c>**/*.cs</c> casa <c>A.cs</c>).
/// </summary>
public sealed class GlobPattern
{
    private readonly Regex _regex;

    public GlobPattern(string pattern)
    {
        Pattern = pattern;
        IsRecursive = pattern.Contains('/') || pattern.Contains("**", StringComparison.Ordinal);
        var options = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
        if (!OperatingSystem.IsLinux())
            options |= RegexOptions.IgnoreCase;

        _regex = new Regex($"^{ToRegex(pattern)}$", options);
    }

    public string Pattern { get; }

    /// <summary>O padrão alcança subpastas (o watcher precisa ser recursivo).</summary>
    public bool IsRecursive { get; }

    public bool IsMatch(string relativePath) => _regex.IsMatch(relativePath.Replace('\\', '/'));

    private static string ToRegex(string pattern)
    {
        var builder = new StringBuilder();
        var braces = 0;
        for (var i = 0; i < pattern.Length; i++)
        {
            var current = pattern[i];
            switch (current)
            {
                case '*' when i + 1 < pattern.Length && pattern[i + 1] == '*':
                    var slash = i + 2 < pattern.Length && pattern[i + 2] == '/';
                    builder.Append(slash ? "(?:.*/)?" : ".*");
                    i += slash ? 2 : 1;
                    break;
                case '*':
                    builder.Append("[^/]*");
                    break;
                case '?':
                    builder.Append("[^/]");
                    break;
                case '{':
                    braces++;
                    builder.Append("(?:");
                    break;
                case '}' when braces > 0:
                    braces--;
                    builder.Append(')');
                    break;
                case ',' when braces > 0:
                    builder.Append('|');
                    break;
                case '[':
                    var end = pattern.IndexOf(']', i + 1);
                    if (end < 0)
                    {
                        builder.Append(@"\[");
                        break;
                    }

                    var set = pattern[(i + 1)..end];
                    builder.Append('[').Append(set.StartsWith('!') ? "^" + Regex.Escape(set[1..]) : Regex.Escape(set)).Append(']');
                    i = end;
                    break;
                default:
                    builder.Append(Regex.Escape(current.ToString()));
                    break;
            }
        }

        return builder.ToString();
    }
}