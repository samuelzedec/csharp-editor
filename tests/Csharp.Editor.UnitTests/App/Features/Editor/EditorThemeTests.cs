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
    [InlineData("main.tf", "source.hcl.terraform")]
    [InlineData("terraform.tfvars", "source.hcl.terraform")]
    [InlineData(".terraform.lock.hcl", "source.hcl")]
    [Trait("Category", "Success")]
    public void ScopeForFile_KnownNames_ShouldResolveGrammar(string fileName, string expected)
    {
        // Act
        var scope = _theme.ScopeForFile(fileName);

        // Assert
        scope.ShouldBe(expected);
    }

    [Theory(DisplayName = "Deve carregar as gramáticas embutidas de Terraform e HCL")]
    [InlineData("source.hcl.terraform")]
    [InlineData("source.hcl")]
    [Trait("Category", "Success")]
    public void GetGrammar_EmbeddedGrammar_ShouldLoad(string scope)
    {
        // Act
        var grammar = _theme.GetGrammar(scope);

        // Assert
        grammar.GetScopeName().ShouldBe(scope);
    }

    [Theory(DisplayName = "Deve colorir como XML as extensões XML do .NET que o TextMateSharp não conhece")]
    [InlineData("RunSolution.slnx")]
    [InlineData("Resources.resx")]
    [InlineData("App.config")]
    [InlineData("test.runsettings")]
    [InlineData("App.csproj")]
    [Trait("Category", "Success")]
    public void ScopeForFile_DotnetXmlFiles_ShouldUseXmlGrammar(string fileName)
    {
        // Act
        var scope = _theme.ScopeForFile(fileName);

        // Assert
        scope.ShouldBe("text.xml");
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