namespace Csharp.Editor.App.Features.Search;

/// <summary>
/// Busca aproximada: as letras da consulta precisam aparecer em ordem no texto. Pontua mais o que
/// começa no início, no começo de palavra (espaço, ponto, sublinhado, troca para maiúscula) e letras
/// seguidas; lacunas custam pouco.
/// </summary>
internal static class FuzzyMatch
{
    public static int? Score(string query, string text)
    {
        if (query.Length == 0)
            return 0;

        var score = 0;
        var position = 0;
        var previous = -2;
        foreach (var character in query)
        {
            if (char.IsWhiteSpace(character))
                continue;

            var found = -1;
            for (var index = position; index < text.Length; index++)
            {
                if (char.ToUpperInvariant(text[index]) == char.ToUpperInvariant(character))
                {
                    found = index;
                    break;
                }
            }

            if (found < 0)
                return null;

            score += 1;
            if (found == 0)
                score += 8;
            else if (IsWordStart(text, found))
                score += 6;

            if (found == previous + 1)
                score += 4;
            else if (previous >= 0)
                score -= Math.Min(3, found - previous - 1);

            previous = found;
            position = found + 1;
        }

        return score - (text.Length / 16);
    }

    private static bool IsWordStart(string text, int index)
    {
        var before = text[index - 1];
        return before is ' ' or '.' or '_' or '-' or '/' or '\\' or '(' || (char.IsLower(before) && char.IsUpper(text[index]));
    }
}