using Csharp.Editor.App.Features.Markdown;

namespace Csharp.Editor.UnitTests.App.Features.Markdown;

public sealed class MarkdownParserTests
{
    private const string Sample = """
        # Visão geral

        Texto com **negrito**, *itálico*, ~~tachado~~, `código` e [link](docs/a.md#seção).

        - [ ] pendente
        - [x] feito

        1. um
        2. dois

        > citação

        ```csharp
        var x = 1;
        ```

        | Nome | Valor |
        | :--- | ---: |
        | a | 1 |

        ![logo](img/logo.png)

        ---

        <div>html</div>
        """;

    [Fact(DisplayName = "Deve converter todos os tipos de bloco com a linha de origem")]
    [Trait("Category", "Success")]
    public void Parse_Sample_ShouldProduceEveryBlockKind()
    {
        // Act
        var blocks = MarkdownParser.Parse(Sample).Blocks;

        // Assert
        blocks.Select(block => block.GetType().Name).ShouldBe(
            ["MdHeading", "MdParagraph", "MdList", "MdList", "MdQuote", "MdCode", "MdTable", "MdImage", "MdRule", "MdCode"]);
        blocks[0].Line.ShouldBe(0);
        blocks[1].Line.ShouldBe(2);
        blocks[5].Line.ShouldBe(12);
    }

    [Fact(DisplayName = "Deve marcar ênfase, código inline e links nos trechos")]
    [Trait("Category", "Success")]
    public void Parse_Paragraph_ShouldKeepInlineStyles()
    {
        // Act
        var paragraph = MarkdownParser.Parse(Sample).Blocks.OfType<MdParagraph>().First();

        // Assert
        paragraph.Spans.ShouldContain(new MdSpan("negrito", MdStyle.Bold));
        paragraph.Spans.ShouldContain(new MdSpan("itálico", MdStyle.Italic));
        paragraph.Spans.ShouldContain(new MdSpan("tachado", MdStyle.Strike));
        paragraph.Spans.ShouldContain(new MdSpan("código", MdStyle.Code));
        paragraph.Spans.ShouldContain(new MdSpan("link", MdStyle.None, "docs/a.md#seção"));
    }

    [Fact(DisplayName = "Deve ler tarefas, listas numeradas, tabela alinhada e código com linguagem")]
    [Trait("Category", "Success")]
    public void Parse_StructuredBlocks_ShouldKeepDetails()
    {
        // Act
        var blocks = MarkdownParser.Parse(Sample).Blocks;
        var tasks = (MdList)blocks[2];
        var numbered = (MdList)blocks[3];
        var code = (MdCode)blocks[5];
        var table = (MdTable)blocks[6];

        // Assert
        tasks.Items.Select(item => item.Checked).ShouldBe([false, true]);
        numbered.Ordered.ShouldBeTrue();
        numbered.Start.ShouldBe(1);
        code.Language.ShouldBe("csharp");
        code.Code.ShouldBe("var x = 1;");
        table.Alignments.ShouldBe([MdAlignment.Left, MdAlignment.Right]);
        table.Header.ShouldHaveSingleItem().Count.ShouldBe(2);
        table.Rows.ShouldHaveSingleItem()[1].ShouldHaveSingleItem().Text.ShouldBe("1");
        ((MdImage)blocks[7]).Source.ShouldBe("img/logo.png");
        ((MdCode)blocks[9]).Language.ShouldBe("html");
    }

    [Fact(DisplayName = "Deve gerar âncoras de título no formato do GitHub e achar a linha delas")]
    [Trait("Category", "Success")]
    public void Parse_Headings_ShouldUseGitHubAnchors()
    {
        // Arrange
        var document = MarkdownParser.Parse("# Visão geral\n\ntexto\n\n## Etapa 1 — Início\n");

        // Act & Assert
        document.Blocks.OfType<MdHeading>().Select(heading => heading.Anchor).ShouldBe(["visão-geral", "etapa-1--início"]);
        document.LineOfAnchor("etapa-1--início").ShouldBe(4);
        document.LineOfAnchor("nao-existe").ShouldBeNull();
    }

    [Fact(DisplayName = "Deve achar o bloco do topo que contém a linha do editor")]
    [Trait("Category", "Success")]
    public void IndexAtLine_ShouldMapEditorLineToBlock()
    {
        // Arrange
        var document = MarkdownParser.Parse(Sample);

        // Act & Assert
        document.IndexAtLine(0).ShouldBe(0);
        document.IndexAtLine(3).ShouldBe(1);
        document.IndexAtLine(13).ShouldBe(5);
        document.IndexAtLine(999).ShouldBe(document.Blocks.Count - 1);
    }
}