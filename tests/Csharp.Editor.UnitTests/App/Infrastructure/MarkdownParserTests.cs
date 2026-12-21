using Csharp.Editor.App.Infrastructure.Markdown;

namespace Csharp.Editor.UnitTests.App.Infrastructure;

public sealed class MarkdownParserTests
{
    [Fact(DisplayName = "Deve separar estilos e links dentro do parágrafo")]
    [Trait("Category", "Success")]
    public void Parse_InlineStyles_ShouldSplitSpans()
    {
        // Act
        var blocks = MarkdownParser.Parse("Veja **forte**, `codigo` e [Order](src/Order.cs#L12).");

        // Assert
        blocks.ShouldHaveSingleItem().ShouldBeOfType<MarkdownParagraph>().Spans.ShouldBe(
        [
            new MarkdownSpan("Veja "),
            new MarkdownSpan("forte", MarkdownStyle.Bold),
            new MarkdownSpan(", "),
            new MarkdownSpan("codigo", MarkdownStyle.Code),
            new MarkdownSpan(" e "),
            new MarkdownSpan("Order", MarkdownStyle.None, "src/Order.cs#L12"),
            new MarkdownSpan("."),
        ]);
    }

    [Fact(DisplayName = "Deve realçar o código C# sem perder nenhum caractere")]
    [Trait("Category", "Success")]
    public void Parse_CSharpFence_ShouldHighlightWholeCode()
    {
        // Act
        var code = MarkdownParser.Parse("```csharp\nvar x = 1; // um\nreturn x;\n```").ShouldHaveSingleItem().ShouldBeOfType<MarkdownCode>();

        // Assert
        code.Language.ShouldBe("csharp");
        code.Code.ShouldBe("var x = 1; // um\nreturn x;");
        string.Concat(code.Spans.Select(span => span.Text)).ShouldBe(code.Code);
        code.Spans.Select(span => span.Color).Distinct().Count().ShouldBeGreaterThan(1);
    }

    [Fact(DisplayName = "Deve mostrar como código o bloco que ainda está chegando, sem a cerca final")]
    [Trait("Category", "Success")]
    public void Parse_UnclosedFence_ShouldStillBeCode()
    {
        // Act
        var blocks = MarkdownParser.Parse("Exemplo:\n\n```csharp\nvar x");

        // Assert
        blocks[^1].ShouldBeOfType<MarkdownCode>().Code.ShouldBe("var x");
    }

    [Fact(DisplayName = "Deve ler lista com tarefas e tabela")]
    [Trait("Category", "Success")]
    public void Parse_TaskListAndTable_ShouldReturnStructuredBlocks()
    {
        // Act
        var blocks = MarkdownParser.Parse("- [x] feito\n- [ ] falta\n\n| A | B |\n| - | - |\n| 1 | 2 |");

        // Assert
        blocks[0].ShouldBeOfType<MarkdownList>().Items.Select(item => item.IsDone).ShouldBe([true, false]);
        var table = blocks[1].ShouldBeOfType<MarkdownTable>();
        table.Rows.Count.ShouldBe(2);
        table.Rows[1][1].ShouldBe([new MarkdownSpan("2")]);
    }

    [Fact(DisplayName = "Deve mostrar HTML como texto, sem interpretar")]
    [Trait("Category", "Success")]
    public void Parse_Html_ShouldStayAsText()
    {
        // Act
        var blocks = MarkdownParser.Parse("<b>oi</b>");

        // Assert
        blocks.ShouldHaveSingleItem().ShouldBeOfType<MarkdownParagraph>().Spans.ShouldBe([new MarkdownSpan("<b>oi</b>")]);
    }

    [Fact(DisplayName = "Deve manter a origem dos blocos anteriores enquanto a resposta cresce")]
    [Trait("Category", "Success")]
    public void Parse_GrowingText_ShouldKeepSourceOfFinishedBlocks()
    {
        // Act
        var before = MarkdownParser.Parse("# Título\n\nPrimeiro.\n\nSegun");
        var after = MarkdownParser.Parse("# Título\n\nPrimeiro.\n\nSegundo parágrafo.");

        // Assert
        after.Take(2).Select(block => block.Source).ShouldBe(before.Take(2).Select(block => block.Source));
        after[2].Source.ShouldNotBe(before[2].Source);
    }
}