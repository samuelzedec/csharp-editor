namespace Csharp.Editor.App.Infrastructure.Markdown;

/// <summary>
/// Bloco pronto para virar controle. <see cref="Source"/> é o trecho original: enquanto não muda, o
/// controle já criado é reaproveitado (uma resposta chegando aos poucos só refaz o último bloco).
/// </summary>
internal abstract record MarkdownBlock(string Source);

internal sealed record MarkdownParagraph(string Source, IReadOnlyList<MarkdownSpan> Spans) : MarkdownBlock(Source);

internal sealed record MarkdownHeading(string Source, int Level, IReadOnlyList<MarkdownSpan> Spans) : MarkdownBlock(Source);

internal sealed record MarkdownCode(string Source, string? Language, string Code, IReadOnlyList<CodeSpan> Spans) : MarkdownBlock(Source);

internal sealed record MarkdownList(string Source, int? Start, IReadOnlyList<MarkdownListItem> Items) : MarkdownBlock(Source);

/// <param name="IsDone">Tarefa concluída ou não; nulo quando o item não é tarefa.</param>
internal sealed record MarkdownListItem(bool? IsDone, IReadOnlyList<MarkdownBlock> Blocks);

internal sealed record MarkdownQuote(string Source, IReadOnlyList<MarkdownBlock> Blocks) : MarkdownBlock(Source);

/// <summary>Tabela; a primeira linha é o cabeçalho.</summary>
internal sealed record MarkdownTable(string Source, IReadOnlyList<IReadOnlyList<IReadOnlyList<MarkdownSpan>>> Rows) : MarkdownBlock(Source);

internal sealed record MarkdownRule(string Source) : MarkdownBlock(Source);

[Flags]
internal enum MarkdownStyle
{
    None = 0,
    Bold = 1,
    Italic = 2,
    Strikethrough = 4,
    Code = 8,
}

internal readonly record struct MarkdownSpan(string Text, MarkdownStyle Style = MarkdownStyle.None, string? Link = null);

/// <summary>Trecho de código com a cor do tema (nula usa a cor normal do texto).</summary>
internal readonly record struct CodeSpan(string Text, string? Color);