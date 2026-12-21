using Csharp.Editor.App.Features.Markdown;

namespace Csharp.Editor.UnitTests.App.Features.Markdown;

public sealed class CodeHighlighterTests
{
    [Fact(DisplayName = "Deve colorir C# com as cores do tema do editor")]
    [Trait("Category", "Success")]
    public void Highlight_CSharp_ShouldUseThemeColors()
    {
        // Act
        var lines = CodeHighlighter.Shared.Highlight("cs", "public sealed class Pedido\n{\n}");

        // Assert
        lines.Count.ShouldBe(3);
        string.Concat(lines[0].Select(token => token.Text)).ShouldBe("public sealed class Pedido");
        lines[0].First(token => token.Text == "public").Color.ShouldBe("#7ECBC7");
        lines[0].First(token => token.Text == "Pedido").Color.ShouldBe("#84BFF9");
    }

    [Theory(DisplayName = "Deve devolver texto puro quando não há gramática para a linguagem")]
    [InlineData(null)]
    [InlineData("mermaid")]
    [InlineData("")]
    [Trait("Category", "Success")]
    public void Highlight_UnknownLanguage_ShouldKeepPlainText(string? language)
    {
        // Act
        var lines = CodeHighlighter.Shared.Highlight(language, "graph TD\n  A --> B");

        // Assert
        lines.Select(line => line.ShouldHaveSingleItem()).Select(token => (token.Text, token.Color)).ShouldBe([("graph TD", null), ("  A --> B", null)]);
    }

    [Fact(DisplayName = "Deve realçar blocos de código aninhados ao converter o documento")]
    [Trait("Category", "Success")]
    public void Parse_WithHighlighter_ShouldHighlightNestedCode()
    {
        // Act
        var document = MarkdownParser.Parse("- item\n\n  ```json\n  { \"a\": 1 }\n  ```\n", CodeHighlighter.Shared.Highlight);

        // Assert
        var code = ((MdList)document.Blocks.ShouldHaveSingleItem()).Items[0].Blocks.OfType<MdCode>().ShouldHaveSingleItem();
        code.Highlighted.ShouldNotBeNull().ShouldHaveSingleItem().Count.ShouldBeGreaterThan(1);
    }
}