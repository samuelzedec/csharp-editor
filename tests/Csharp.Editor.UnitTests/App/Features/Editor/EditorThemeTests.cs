using Csharp.Editor.App.Features.Editor;

namespace Csharp.Editor.UnitTests.App.Features.Editor;

public sealed class EditorThemeTests
{
    private readonly EditorTheme _theme = new();

    [Theory(DisplayName = "Deve achar a gramática de arquivos sem extensão pelo nome")]
    [InlineData("Dockerfile", "source.dockerfile")]
    [InlineData("Dockerfile.prod", "source.dockerfile")]
    [InlineData("api.dockerfile", "source.dockerfile")]
    [InlineData("Makefile", "source.makefile")]
    [InlineData("Program.cs", "source.cs")]
    [Trait("Category", "Success")]
    public void ScopeForFile_KnownNames_ShouldResolveGrammar(string fileName, string expected)
    {
        // Act
        var scope = _theme.ScopeForFile(fileName);

        // Assert
        scope.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve ficar sem gramática para nome desconhecido sem extensão")]
    [Trait("Category", "Failed")]
    public void ScopeForFile_UnknownName_ShouldReturnNull()
    {
        // Act
        var scope = _theme.ScopeForFile("LICENSE");

        // Assert
        scope.ShouldBeNull();
    }
}