using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Csharp.Editor.App.Infrastructure.Markdown;

/// <summary>Markdown (com tabelas, tarefas e riscado do GFM) → blocos próprios. HTML embutido sai como texto.</summary>
internal static class MarkdownParser
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseTaskLists()
        .UseAutoLinks()
        .UseEmphasisExtras(Markdig.Extensions.EmphasisExtras.EmphasisExtraOptions.Strikethrough)
        .DisableHtml()
        .Build();

    public static IReadOnlyList<MarkdownBlock> Parse(string text) => Blocks(Markdig.Markdown.Parse(text, Pipeline), text);

    private static List<MarkdownBlock> Blocks(ContainerBlock container, string text)
    {
        var blocks = new List<MarkdownBlock>();
        foreach (var block in container)
        {
            if (Convert(block, text) is { } converted)
                blocks.Add(converted);
        }

        return blocks;
    }

    private static MarkdownBlock? Convert(Block block, string text)
    {
        var source = SourceOf(block, text);
        return block switch
        {
            HeadingBlock heading => new MarkdownHeading(source, heading.Level, Spans(heading.Inline)),
            ParagraphBlock paragraph => new MarkdownParagraph(source, Spans(paragraph.Inline)),
            CodeBlock code => Code(code, source),
            ListBlock list => new MarkdownList(source, list.IsOrdered ? int.TryParse(list.OrderedStart, out var start) ? start : 1 : null, [.. list.OfType<ListItemBlock>().Select(item => new MarkdownListItem(TaskState(item), Blocks(item, text)))]),
            QuoteBlock quote => new MarkdownQuote(source, Blocks(quote, text)),
            Table table => new MarkdownTable(source, [.. table.OfType<TableRow>().Select(row => (IReadOnlyList<IReadOnlyList<MarkdownSpan>>)[.. row.OfType<TableCell>().Select(cell => cell is [ParagraphBlock content] ? Spans(content.Inline) : [])])]),
            ThematicBreakBlock => new MarkdownRule(source),
            _ => null,
        };
    }

    private static MarkdownCode Code(CodeBlock block, string source)
    {
        var code = block.Lines.ToString().ReplaceLineEndings("\n").TrimEnd('\n');
        var language = (block as FencedCodeBlock)?.Info is { Length: > 0 } info ? info.Split(' ', ':', ',')[0] : null;
        return new MarkdownCode(source, language, code, CodeHighlighter.Highlight(code, language));
    }

    private static string SourceOf(Block block, string text)
    {
        var start = Math.Clamp(block.Span.Start, 0, text.Length);
        return text[start..Math.Clamp(block.Span.End + 1, start, text.Length)];
    }

    private static bool? TaskState(ListItemBlock item) =>
        item is [ParagraphBlock { Inline.FirstChild: TaskList task }, ..] ? task.Checked : null;

    private static List<MarkdownSpan> Spans(ContainerInline? inlines)
    {
        var spans = new List<MarkdownSpan>();
        if (inlines is not null)
            Append(spans, inlines, MarkdownStyle.None, null);

        return spans;
    }

    private static void Append(List<MarkdownSpan> spans, ContainerInline container, MarkdownStyle style, string? link)
    {
        foreach (var inline in container)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    Add(spans, literal.Content.ToString(), style, link);
                    break;
                case CodeInline code:
                    Add(spans, code.Content, style | MarkdownStyle.Code, link);
                    break;
                case LineBreakInline lineBreak:
                    Add(spans, lineBreak.IsHard ? "\n" : " ", style, link);
                    break;
                case HtmlEntityInline entity:
                    Add(spans, entity.Transcoded.ToString(), style, link);
                    break;
                case AutolinkInline autolink:
                    Add(spans, autolink.Url, style, autolink.Url);
                    break;
                case LinkInline target:
                    Append(spans, target, style, target.Url ?? link);
                    break;
                case EmphasisInline { DelimiterChar: '~' } strikethrough:
                    Append(spans, strikethrough, style | MarkdownStyle.Strikethrough, link);
                    break;
                case EmphasisInline emphasis:
                    Append(spans, emphasis, style | (emphasis.DelimiterCount == 2 ? MarkdownStyle.Bold : MarkdownStyle.Italic), link);
                    break;
                case TaskList:
                    break;
                case ContainerInline nested:
                    Append(spans, nested, style, link);
                    break;
            }
        }
    }

    private static void Add(List<MarkdownSpan> spans, string text, MarkdownStyle style, string? link)
    {
        if (text.Length == 0)
            return;

        if (spans is [.., var last] && last.Style == style && last.Link == link)
            spans[^1] = last with { Text = last.Text + text };
        else
            spans.Add(new MarkdownSpan(text, style, link));
    }
}