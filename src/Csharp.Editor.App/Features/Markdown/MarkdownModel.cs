namespace Csharp.Editor.App.Features.Markdown;

[Flags]
internal enum MdStyle
{
    None = 0,
    Bold = 1,
    Italic = 2,
    Strike = 4,
    Code = 8,
}

/// <summary>Trecho de texto com estilo; <see cref="Link"/> preenchido = clicável.</summary>
internal sealed record MdSpan(string Text, MdStyle Style = MdStyle.None, string? Link = null);

/// <summary>Bloco renderizável; <see cref="Line"/> é a linha de origem (0-based), para a rolagem sincronizada.</summary>
internal abstract record MdBlock(int Line);

internal sealed record MdHeading(int Line, int Level, IReadOnlyList<MdSpan> Spans, string? Anchor) : MdBlock(Line);

internal sealed record MdParagraph(int Line, IReadOnlyList<MdSpan> Spans) : MdBlock(Line);

internal sealed record MdImage(int Line, string Source, string Alt) : MdBlock(Line);

internal sealed record MdListItem(int Line, bool? Checked, IReadOnlyList<MdBlock> Blocks);

internal sealed record MdList(int Line, bool Ordered, int Start, IReadOnlyList<MdListItem> Items) : MdBlock(Line);

internal sealed record MdQuote(int Line, IReadOnlyList<MdBlock> Blocks) : MdBlock(Line);

/// <summary>Bloco de código; HTML embutido e Mermaid também vêm aqui nesta fase.</summary>
internal sealed record MdCode(int Line, string? Language, string Code) : MdBlock(Line)
{
    /// <summary>Linhas realçadas pelo TextMate; <c>null</c> = sem realce (texto puro).</summary>
    public IReadOnlyList<IReadOnlyList<CodeToken>>? Highlighted { get; init; }
}

internal enum MdAlignment
{
    Left,
    Center,
    Right,
}

internal sealed record MdTable(int Line, IReadOnlyList<MdAlignment> Alignments, IReadOnlyList<IReadOnlyList<IReadOnlyList<MdSpan>>> Header, IReadOnlyList<IReadOnlyList<IReadOnlyList<MdSpan>>> Rows) : MdBlock(Line);

internal sealed record MdRule(int Line) : MdBlock(Line);

internal sealed record MdDocument(IReadOnlyList<MdBlock> Blocks)
{
    public static readonly MdDocument Empty = new([]);

    /// <summary>Linha de origem do título com a âncora (formato do GitHub), se existir.</summary>
    public int? LineOfAnchor(string anchor) =>
        Flatten(Blocks).OfType<MdHeading>().FirstOrDefault(heading => string.Equals(heading.Anchor, anchor, StringComparison.OrdinalIgnoreCase))?.Line;

    /// <summary>Blocos do topo cuja linha de origem é a maior que não passa de <paramref name="line"/>.</summary>
    public int IndexAtLine(int line)
    {
        var index = 0;
        for (var i = 0; i < Blocks.Count; i++)
        {
            if (Blocks[i].Line > line)
                break;

            index = i;
        }

        return index;
    }

    private static IEnumerable<MdBlock> Flatten(IEnumerable<MdBlock> blocks)
    {
        foreach (var block in blocks)
        {
            yield return block;
            var children = block switch
            {
                MdQuote quote => quote.Blocks,
                MdList list => list.Items.SelectMany(item => item.Blocks).ToList(),
                _ => [],
            };

            foreach (var child in Flatten(children))
                yield return child;
        }
    }
}