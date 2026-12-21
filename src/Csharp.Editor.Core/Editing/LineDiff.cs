namespace Csharp.Editor.Core.Editing;

public enum DiffLineKind
{
    Unchanged,
    Removed,
    Added,
}

/// <summary>Linha do diff. O número (a partir de 1) é o do texto antigo nas removidas e o do novo nas demais.</summary>
public readonly record struct DiffLine(DiffLineKind Kind, string Text, int Number);

/// <summary>
/// Diferença por linha entre dois textos, numa lista só: em cada trecho alterado, as removidas vêm antes
/// das adicionadas. A quebra de linha (CRLF ou LF) não conta como diferença.
/// </summary>
public sealed class LineDiff
{
    /// <summary>
    /// Limite de edições procuradas pelo algoritmo de Myers. Textos mais diferentes que isso saem como
    /// "tudo removido, tudo adicionado" no trecho do meio: exato, só menos bonito.
    /// </summary>
    private const int MaxEdits = 2_000;

    private LineDiff(IReadOnlyList<DiffLine> lines)
    {
        Lines = lines;
        Added = lines.Count(line => line.Kind == DiffLineKind.Added);
        Removed = lines.Count(line => line.Kind == DiffLineKind.Removed);
    }

    public IReadOnlyList<DiffLine> Lines { get; }

    public int Added { get; }

    public int Removed { get; }

    public bool HasChanges => Added + Removed > 0;

    /// <summary>Índice da primeira linha alterada, ou -1.</summary>
    public int FirstChange
    {
        get
        {
            for (var i = 0; i < Lines.Count; i++)
            {
                if (Lines[i].Kind != DiffLineKind.Unchanged)
                    return i;
            }

            return -1;
        }
    }

    public static LineDiff Compute(string oldText, string newText)
    {
        var before = Split(oldText);
        var after = Split(newText);
        var shared = Math.Min(before.Length, after.Length);

        var prefix = 0;
        while (prefix < shared && before[prefix] == after[prefix])
            prefix++;

        var suffix = 0;
        while (suffix < shared - prefix && before[^(suffix + 1)] == after[^(suffix + 1)])
            suffix++;

        var lines = new List<DiffLine>(before.Length + after.Length);
        for (var i = 0; i < prefix; i++)
            lines.Add(new DiffLine(DiffLineKind.Unchanged, after[i], i + 1));

        AppendMiddle(lines, before.AsSpan(prefix, before.Length - prefix - suffix), after.AsSpan(prefix, after.Length - prefix - suffix), prefix);

        for (var i = after.Length - suffix; i < after.Length; i++)
            lines.Add(new DiffLine(DiffLineKind.Unchanged, after[i], i + 1));

        return new LineDiff(lines);
    }

    private static string[] Split(string text) => text.Length == 0 ? [] : text.ReplaceLineEndings("\n").Split('\n');

    private static void AppendMiddle(List<DiffLine> lines, ReadOnlySpan<string> before, ReadOnlySpan<string> after, int offset)
    {
        var kept = CommonLines(before, after);
        var (oldIndex, newIndex) = (0, 0);
        foreach (var (oldKept, newKept) in kept.Append((before.Length, after.Length)))
        {
            for (; oldIndex < oldKept; oldIndex++)
                lines.Add(new DiffLine(DiffLineKind.Removed, before[oldIndex], offset + oldIndex + 1));
            for (; newIndex < newKept; newIndex++)
                lines.Add(new DiffLine(DiffLineKind.Added, after[newIndex], offset + newIndex + 1));

            if (newIndex >= after.Length || oldIndex >= before.Length)
                continue;

            lines.Add(new DiffLine(DiffLineKind.Unchanged, after[newIndex], offset + newIndex + 1));
            (oldIndex, newIndex) = (oldIndex + 1, newIndex + 1);
        }
    }

    /// <summary>Myers: pares (antigo, novo) da maior subsequência comum, em ordem crescente.</summary>
    private static List<(int Old, int New)> CommonLines(ReadOnlySpan<string> before, ReadOnlySpan<string> after)
    {
        if (before.Length == 0 || after.Length == 0)
            return [];

        var limit = Math.Min(before.Length + after.Length, MaxEdits);
        var furthest = new int[(2 * limit) + 2];
        var history = new List<int[]>();
        for (var edits = 0; edits <= limit; edits++)
        {
            history.Add(furthest[(limit - edits)..(limit + edits + 2)]);
            for (var diagonal = -edits; diagonal <= edits; diagonal += 2)
            {
                var down = diagonal == -edits || (diagonal != edits && furthest[limit + diagonal - 1] < furthest[limit + diagonal + 1]);
                var x = down ? furthest[limit + diagonal + 1] : furthest[limit + diagonal - 1] + 1;
                while (x < before.Length && x - diagonal < after.Length && before[x] == after[x - diagonal])
                    x++;

                furthest[limit + diagonal] = x;
                if (x >= before.Length && x - diagonal >= after.Length)
                    return Backtrack(history, before.Length, after.Length);
            }
        }

        return [];
    }

    private static List<(int Old, int New)> Backtrack(List<int[]> history, int x, int y)
    {
        var pairs = new List<(int Old, int New)>();
        for (var edits = history.Count - 1; edits >= 0; edits--)
        {
            var furthest = history[edits];
            var diagonal = x - y;
            var down = diagonal == -edits || (diagonal != edits && furthest[edits + diagonal - 1] < furthest[edits + diagonal + 1]);
            var previousDiagonal = down ? diagonal + 1 : diagonal - 1;
            var previousX = edits == 0 ? 0 : furthest[edits + previousDiagonal];
            var previousY = edits == 0 ? 0 : previousX - previousDiagonal;
            while (x > previousX && y > previousY)
                pairs.Add((--x, --y));

            (x, y) = (previousX, previousY);
        }

        pairs.Reverse();
        return pairs;
    }
}