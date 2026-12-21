using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

using MarkdigTable = Markdig.Extensions.Tables.Table;

namespace Csharp.Editor.App.Features.Markdown;

/// <summary>
/// Markdown → <see cref="MdDocument"/> com Markdig (ADR-0013): GFM (tabelas, tarefas, tachado,
/// autolinks) e âncoras de título no formato do GitHub. Sem UI; roda fora da UI thread.
/// </summary>
internal static class MarkdownParser
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseTaskLists()
        .UseEmphasisExtras()
        .UseAutoLinks()
        .UseAutoIdentifiers(AutoIdentifierOptions.GitHub)
        .Build();

    /// <param name="highlight">Realce dos blocos de código (linguagem, código); <c>null</c> = sem realce.</param>
    public static MdDocument Parse(string markdown, Func<string?, string, IReadOnlyList<IReadOnlyList<CodeToken>>>? highlight = null)
    {
        var blocks = Markdig.Markdown.Parse(markdown, Pipeline).SelectMany(ToBlocks).ToList();
        return new(highlight is null ? blocks : [.. blocks.Select(block => Highlight(block, highlight))]);
    }

    private static MdBlock Highlight(MdBlock block, Func<string?, string, IReadOnlyList<IReadOnlyList<CodeToken>>> highlight) => block switch
    {
        MdCode code => code with { Highlighted = highlight(code.Language, code.Code) },
        MdQuote quote => quote with { Blocks = [.. quote.Blocks.Select(child => Highlight(child, highlight))] },
        MdList list => list with { Items = [.. list.Items.Select(item => item with { Blocks = [.. item.Blocks.Select(child => Highlight(child, highlight))] })] },
        _ => block,
    };

    private static IEnumerable<MdBlock> ToBlocks(Block block)
    {
        switch (block)
        {
            case HeadingBlock heading:
                yield return new MdHeading(heading.Line, heading.Level, Spans(heading.Inline), heading.GetAttributes().Id);
                break;
            case ParagraphBlock paragraph when SoleImage(paragraph.Inline) is { } image:
                yield return new MdImage(paragraph.Line, image.Url ?? string.Empty, PlainText(image));
                break;
            case ParagraphBlock paragraph:
                yield return new MdParagraph(paragraph.Line, Spans(paragraph.Inline));
                break;
            case ListBlock list:
                yield return new MdList(
                    list.Line,
                    list.IsOrdered,
                    int.TryParse(list.OrderedStart, out var start) ? start : 1,
                    [.. list.OfType<ListItemBlock>().Select(ToListItem)]);
                break;
            case QuoteBlock quote:
                yield return new MdQuote(quote.Line, [.. quote.SelectMany(ToBlocks)]);
                break;
            case FencedCodeBlock fenced:
                yield return new MdCode(fenced.Line, string.IsNullOrWhiteSpace(fenced.Info) ? null : fenced.Info.Trim(), fenced.Lines.ToString());
                break;
            case HtmlBlock html:
                yield return new MdCode(html.Line, "html", html.Lines.ToString());
                break;
            case CodeBlock code:
                yield return new MdCode(code.Line, null, code.Lines.ToString());
                break;
            case MarkdigTable table:
                yield return ToTable(table);
                break;
            case ThematicBreakBlock rule:
                yield return new MdRule(rule.Line);
                break;
            case ContainerBlock container:
                foreach (var child in container.SelectMany(ToBlocks))
                    yield return child;
                break;
        }
    }

    private static MdListItem ToListItem(ListItemBlock item)
    {
        bool? isChecked = item.FirstOrDefault() is ParagraphBlock { Inline.FirstChild: TaskList task } ? task.Checked : null;
        return new MdListItem(item.Line, isChecked, [.. item.SelectMany(ToBlocks)]);
    }

    private static MdTable ToTable(MarkdigTable table)
    {
        var alignments = table.ColumnDefinitions.Select(column => column.Alignment switch
        {
            TableColumnAlign.Center => MdAlignment.Center,
            TableColumnAlign.Right => MdAlignment.Right,
            _ => MdAlignment.Left,
        }).ToList();

        List<IReadOnlyList<IReadOnlyList<MdSpan>>> header = [];
        List<IReadOnlyList<IReadOnlyList<MdSpan>>> rows = [];
        foreach (var row in table.OfType<TableRow>())
        {
            IReadOnlyList<IReadOnlyList<MdSpan>> cells = [.. row.OfType<TableCell>().Select(cell =>
                (IReadOnlyList<MdSpan>)[.. cell.OfType<ParagraphBlock>().SelectMany(paragraph => Spans(paragraph.Inline))])];
            (row.IsHeader ? header : rows).Add(cells);
        }

        return new MdTable(table.Line, alignments, header, rows);
    }

    private static LinkInline? SoleImage(ContainerInline? inline) =>
        inline?.FirstChild is LinkInline { IsImage: true } image && image.NextSibling is null ? image : null;

    private static List<MdSpan> Spans(ContainerInline? inline)
    {
        List<MdSpan> spans = [];
        if (inline is not null)
            Collect(inline, MdStyle.None, null, spans);

        return spans;
    }

    private static void Collect(ContainerInline container, MdStyle style, string? link, List<MdSpan> spans)
    {
        foreach (var inline in container)
        {
            switch (inline)
            {
                case TaskList:
                    break;
                case LiteralInline literal:
                    spans.Add(new MdSpan(literal.Content.ToString(), style, link));
                    break;
                case CodeInline code:
                    spans.Add(new MdSpan(code.Content, style | MdStyle.Code, link));
                    break;
                case LineBreakInline lineBreak:
                    spans.Add(new MdSpan(lineBreak.IsHard ? "\n" : " ", style, link));
                    break;
                case HtmlEntityInline entity:
                    spans.Add(new MdSpan(entity.Transcoded.ToString(), style, link));
                    break;
                case HtmlInline html:
                    spans.Add(new MdSpan(html.Tag, style | MdStyle.Code, link));
                    break;
                case AutolinkInline autolink:
                    spans.Add(new MdSpan(autolink.Url, style, autolink.IsEmail ? $"mailto:{autolink.Url}" : autolink.Url));
                    break;
                case LinkInline { IsImage: true } image:
                    spans.Add(new MdSpan(PlainText(image) is { Length: > 0 } alt ? alt : image.Url ?? string.Empty, style | MdStyle.Italic, image.Url));
                    break;
                case LinkInline anchor:
                    Collect(anchor, style, anchor.Url, spans);
                    break;
                case EmphasisInline emphasis:
                    var added = emphasis.DelimiterChar is '~' ? MdStyle.Strike : emphasis.DelimiterCount >= 2 ? MdStyle.Bold : MdStyle.Italic;
                    Collect(emphasis, style | added, link, spans);
                    break;
                case ContainerInline nested:
                    Collect(nested, style, link, spans);
                    break;
            }
        }
    }

    private static string PlainText(ContainerInline container)
    {
        List<MdSpan> spans = [];
        Collect(container, MdStyle.None, null, spans);
        return string.Concat(spans.Select(span => span.Text));
    }
}