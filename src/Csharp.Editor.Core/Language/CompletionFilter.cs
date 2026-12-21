namespace Csharp.Editor.Core.Language;

/// <summary>
/// Filtro local do popup de completion: aceita prefixo (sem diferenciar maiúsculas) e iniciais em
/// CamelCase (<c>SB</c> casa com <c>StringBuilder</c>), e ordena prefixo exato antes de CamelCase.
/// </summary>
public static class CompletionFilter
{
    public static IReadOnlyList<CompletionEntry> Apply(IEnumerable<CompletionEntry> entries, string typed) =>
        [.. entries
            .Select(entry => (Entry: entry, Score: Score(entry.EffectiveFilterText, typed)))
            .Where(candidate => candidate.Score > 0)
            .OrderByDescending(candidate => candidate.Score)
            .ThenBy(candidate => candidate.Entry.EffectiveSortText, StringComparer.Ordinal)
            .Select(candidate => candidate.Entry)];

    public static int Score(string candidate, string typed)
    {
        if (typed.Length == 0)
            return 1;

        if (candidate.StartsWith(typed, StringComparison.Ordinal))
            return 4;

        if (candidate.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
            return 3;

        return MatchesCamelHumps(candidate, typed) ? 2 : 0;
    }

    private static bool MatchesCamelHumps(string candidate, string typed)
    {
        var typedIndex = 0;
        for (var i = 0; i < candidate.Length && typedIndex < typed.Length; i++)
        {
            var isHump = i == 0 || char.IsUpper(candidate[i]) || (candidate[i - 1] == '_' && candidate[i] != '_');
            if (isHump && char.ToUpperInvariant(candidate[i]) == char.ToUpperInvariant(typed[typedIndex]))
                typedIndex++;
        }

        return typedIndex == typed.Length;
    }
}
