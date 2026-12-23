using System.Text;

namespace Csharp.Editor.Core.Language;

/// <summary>
/// Expansão mínima de snippet LSP: as paradas (<c>$1</c>, <c>${1}</c>, <c>${1:texto}</c>, <c>$0</c>) viram
/// o texto padrão delas, e o cursor fica na primeira parada (<c>$1</c>), senão na final (<c>$0</c>), senão no fim.
/// </summary>
public static class Snippet
{
    public static (string Text, int Caret) Expand(string snippet)
    {
        var text = new StringBuilder(snippet.Length);
        var stops = new SortedDictionary<int, int>();
        Append(snippet, 0, snippet.Length, text, stops);
        var caret = stops.Keys.FirstOrDefault(stop => stop > 0) is var first and > 0 ? stops[first]
            : stops.TryGetValue(0, out var final) ? final
            : text.Length;
        return (text.ToString(), caret);
    }

    private static void Append(string snippet, int from, int to, StringBuilder text, SortedDictionary<int, int> stops)
    {
        var index = from;
        while (index < to)
        {
            var current = snippet[index];
            if (current == '\\' && index + 1 < to && snippet[index + 1] is '$' or '}' or '\\')
            {
                text.Append(snippet[index + 1]);
                index += 2;
                continue;
            }

            if (current == '$' && index + 1 < to)
            {
                if (char.IsAsciiDigit(snippet[index + 1]))
                {
                    var end = index + 1;
                    while (end < to && char.IsAsciiDigit(snippet[end]))
                        end++;

                    stops.TryAdd(int.Parse(snippet.AsSpan(index + 1, end - index - 1), System.Globalization.CultureInfo.InvariantCulture), text.Length);
                    index = end;
                    continue;
                }

                if (snippet[index + 1] == '{' && Placeholder(snippet, index, to) is { } placeholder)
                {
                    stops.TryAdd(placeholder.Number, text.Length);
                    if (placeholder.DefaultStart < placeholder.Close)
                        Append(snippet, placeholder.DefaultStart, placeholder.Close, text, stops);

                    index = placeholder.Close + 1;
                    continue;
                }
            }

            text.Append(current);
            index++;
        }
    }

    /// <summary><c>${n}</c> ou <c>${n:padrão}</c> (o padrão pode ter outras paradas); nulo se não fechar.</summary>
    private static (int Number, int DefaultStart, int Close)? Placeholder(string snippet, int dollar, int to)
    {
        var digits = dollar + 2;
        var end = digits;
        while (end < to && char.IsAsciiDigit(snippet[end]))
            end++;

        if (end == digits || end >= to || snippet[end] is not (':' or '}'))
            return null;

        var number = int.Parse(snippet.AsSpan(digits, end - digits), System.Globalization.CultureInfo.InvariantCulture);
        if (snippet[end] == '}')
            return (number, end, end);

        var depth = 0;
        for (var index = end + 1; index < to; index++)
        {
            if (snippet[index] == '\\')
            {
                index++;
                continue;
            }

            if (snippet[index] == '{')
                depth++;
            else if (snippet[index] == '}' && depth-- == 0)
                return (number, end + 1, index);
        }

        return null;
    }
}