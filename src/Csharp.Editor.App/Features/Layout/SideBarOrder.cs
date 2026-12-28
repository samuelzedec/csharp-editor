using Csharp.Editor.App.Features.Commands;

namespace Csharp.Editor.App.Features.Layout;

internal enum SideBarGroup
{
    Top,
    Bottom,
}

/// <summary>
/// Ordem dos ícones da barra lateral nos grupos de cima e de baixo, pelo id do comando de cada ferramenta.
/// Só conhece as ferramentas de <see cref="Default"/>: id desconhecido é descartado e ferramenta que falta
/// na ordem salva entra no fim do grupo padrão dela.
/// </summary>
internal sealed record SideBarOrder(IReadOnlyList<string> Top, IReadOnlyList<string> Bottom)
{
    public static readonly SideBarOrder Default = new(
        [CommandIds.ViewToggleExplorer, CommandIds.ViewToggleDatabase],
        [CommandIds.ViewToggleProblems, CommandIds.ViewToggleTerminal, CommandIds.ViewToggleTests, CommandIds.ViewToggleRun, CommandIds.ViewToggleDebug, CommandIds.ViewToggleResults, CommandIds.ClaudeToggle]);

    public IReadOnlyList<string> this[SideBarGroup group] => group == SideBarGroup.Top ? Top : Bottom;

    /// <summary>Ordem salva corrigida: sem id desconhecido ou repetido, com as ferramentas novas no fim do grupo padrão.</summary>
    public static SideBarOrder Resolve(IReadOnlyList<string>? top, IReadOnlyList<string>? bottom)
    {
        if (top is null && bottom is null)
            return Default;

        var known = Default.Top.Concat(Default.Bottom).ToHashSet(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        List<string> Keep(IReadOnlyList<string>? ids) => [.. (ids ?? []).Where(id => known.Contains(id) && seen.Add(id))];

        var (resolvedTop, resolvedBottom) = (Keep(top), Keep(bottom));
        resolvedTop.AddRange(Default.Top.Where(seen.Add));
        resolvedBottom.AddRange(Default.Bottom.Where(seen.Add));
        return new SideBarOrder(resolvedTop, resolvedBottom);
    }

    /// <summary>
    /// Move o ícone para a posição <paramref name="index"/> do grupo, contada com o ícone ainda no lugar
    /// antigo (a fenda onde o indicador de arrasto está). Id desconhecido não muda nada.
    /// </summary>
    public SideBarOrder Move(string id, SideBarGroup group, int index)
    {
        var source = Top.Contains(id, StringComparer.Ordinal) ? SideBarGroup.Top : Bottom.Contains(id, StringComparer.Ordinal) ? SideBarGroup.Bottom : (SideBarGroup?)null;
        if (source is not { } from)
            return this;

        List<string> top = [.. Top], bottom = [.. Bottom];
        var (origin, target) = (from == SideBarGroup.Top ? top : bottom, group == SideBarGroup.Top ? top : bottom);
        var oldIndex = origin.IndexOf(id);
        origin.RemoveAt(oldIndex);
        if (from == group && oldIndex < index)
            index--;

        target.Insert(Math.Clamp(index, 0, target.Count), id);
        return new SideBarOrder(top, bottom);
    }

    public bool SameAs(SideBarOrder other) => Top.SequenceEqual(other.Top, StringComparer.Ordinal) && Bottom.SequenceEqual(other.Bottom, StringComparer.Ordinal);
}