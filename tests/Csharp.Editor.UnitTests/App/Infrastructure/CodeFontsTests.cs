using Csharp.Editor.App.Infrastructure;

namespace Csharp.Editor.UnitTests.App.Infrastructure;

public sealed class CodeFontsTests
{
    [Fact(DisplayName = "Deve trocar JetBrains Mono pela fonte embutida e manter as alternativas")]
    [Trait("Category", "Success")]
    public void Resolve_DefaultList_ShouldUseEmbeddedFont()
    {
        // Act
        var resolved = CodeFonts.Resolve("JetBrains Mono, Menlo,  monospace");

        // Assert
        resolved.ShouldBe("fonts:JetBrainsMono#JetBrains Mono, Menlo, monospace");
    }

    [Fact(DisplayName = "Não deve mexer numa lista sem JetBrains Mono")]
    [Trait("Category", "Success")]
    public void Resolve_OtherFonts_ShouldKeepList()
    {
        // Act & Assert
        CodeFonts.Resolve("Fira Code, Menlo").ShouldBe("Fira Code, Menlo");
    }
}