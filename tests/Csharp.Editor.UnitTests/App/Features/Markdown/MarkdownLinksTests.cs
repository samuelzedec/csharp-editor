using Csharp.Editor.App.Features.Markdown;

namespace Csharp.Editor.UnitTests.App.Features.Markdown;

public sealed class MarkdownLinksTests
{
    private static readonly string Document = Path.Combine(Path.GetTempPath(), "docs", "specs", "fase.md");

    [Fact(DisplayName = "Deve resolver link relativo com âncora para um arquivo ao lado do .md")]
    [Trait("Category", "Success")]
    public void Resolve_RelativeWithAnchor_ShouldPointToFile()
    {
        // Act
        var target = MarkdownLinks.Resolve("../adr/0001-processos.md#decis%C3%A3o", Document);

        // Assert
        var file = target.ShouldBeOfType<LinkTarget.File>();
        file.Path.ShouldBe(Path.GetFullPath(Path.Combine(Path.GetTempPath(), "docs", "adr", "0001-processos.md")));
        file.Anchor.ShouldBe("decisão");
    }

    [Theory(DisplayName = "Deve separar links externos, âncoras locais e esquemas não suportados")]
    [InlineData("https://github.com", "External")]
    [InlineData("mailto:a@b.c", "External")]
    [InlineData("#visão-geral", "Heading")]
    [InlineData("src/Program.cs", "File")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("", null)]
    [Trait("Category", "Success")]
    public void Resolve_Kinds_ShouldClassify(string href, string? expected)
    {
        // Act
        var target = MarkdownLinks.Resolve(href, Document);

        // Assert
        target?.GetType().Name.ShouldBe(expected);
        if (expected is null)
            target.ShouldBeNull();
    }
}