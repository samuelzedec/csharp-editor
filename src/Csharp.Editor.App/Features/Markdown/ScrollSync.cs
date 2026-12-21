namespace Csharp.Editor.App.Features.Markdown;

/// <summary>
/// Rolagem sincronizada do modo Dividido: cada bloco do topo é um par de âncoras (topo da linha de
/// origem no editor, topo do controle na pré-visualização). Entre duas âncoras a posição é interpolada.
/// </summary>
internal static class ScrollSync
{
    /// <param name="position">Deslocamento vertical do lado que rolou.</param>
    /// <param name="from">Âncoras do lado que rolou, em ordem crescente.</param>
    /// <param name="to">Âncoras correspondentes do outro lado (mesmo tamanho).</param>
    public static double Map(double position, IReadOnlyList<double> from, IReadOnlyList<double> to)
    {
        if (from.Count == 0 || from.Count != to.Count)
            return 0;

        if (position <= from[0])
            return to[0];

        for (var i = 1; i < from.Count; i++)
        {
            if (position > from[i])
                continue;

            var span = from[i] - from[i - 1];
            var fraction = span <= 0 ? 1 : (position - from[i - 1]) / span;
            return to[i - 1] + (fraction * (to[i] - to[i - 1]));
        }

        return to[^1] + (position - from[^1]);
    }

    /// <summary>Garante âncoras crescentes (blocos ainda sem layout voltam com o topo do anterior).</summary>
    public static double[] Monotonic(IEnumerable<double> anchors)
    {
        var result = anchors.ToArray();
        for (var i = 1; i < result.Length; i++)
            result[i] = Math.Max(result[i], result[i - 1]);

        return result;
    }
}