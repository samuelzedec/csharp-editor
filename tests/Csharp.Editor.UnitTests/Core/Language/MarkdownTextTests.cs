using Csharp.Editor.Core.Language;

namespace Csharp.Editor.UnitTests.Core.Language;

public sealed class MarkdownTextTests
{
    [Fact(DisplayName = "Deve remover cercas de código, ênfase e crases do hover")]
    [Trait("Category", "Success")]
    public void ToPlainText_HoverMarkdown_ShouldStripFormatting()
    {
        // Arrange
        const string markdown = """
            ```csharp
            void Console.WriteLine(string? value)
            ```
            Escreve o **valor** em `stdout`.
            """;

        // Act
        var text = MarkdownText.ToPlainText(markdown);

        // Assert
        text.ShouldBe("void Console.WriteLine(string? value)\nEscreve o valor em stdout.");
    }

    [Fact(DisplayName = "Deve manter só o texto de links e caracteres escapados")]
    [Trait("Category", "Success")]
    public void ToPlainText_LinksAndEscapes_ShouldKeepText()
    {
        // Arrange
        const string markdown = @"Veja [List\<T\>](https://learn.microsoft.com) e snake\_case";

        // Act
        var text = MarkdownText.ToPlainText(markdown);

        // Assert
        text.ShouldBe("Veja List<T> e snake_case");
    }

    [Fact(DisplayName = "Deve juntar linhas em branco repetidas e separadores")]
    [Trait("Category", "Success")]
    public void ToPlainText_RulesAndBlankLines_ShouldCollapse()
    {
        // Arrange
        const string markdown = "Assinatura\n\n---\n\n\nDocumentação";

        // Act
        var text = MarkdownText.ToPlainText(markdown);

        // Assert
        text.ShouldBe("Assinatura\n\nDocumentação");
    }

    [Fact(DisplayName = "Deve manter sublinhados e asteriscos dentro de blocos de código")]
    [Trait("Category", "Success")]
    public void ToPlainText_CodeBlock_ShouldKeepIdentifiersIntact()
    {
        // Arrange
        var markdown = "```csharp\n(Campo) readonly List<OrderLine> Order._lines\nint* p = __x_;\n```\nTexto _ênfase_ fora.";

        // Act
        var text = MarkdownText.ToPlainText(markdown);

        // Assert
        text.ShouldBe("(Campo) readonly List<OrderLine> Order._lines\nint* p = __x_;\nTexto ênfase fora.");
    }
}