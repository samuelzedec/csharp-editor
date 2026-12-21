using Csharp.Editor.Protocol.Lsp.Files;

namespace Csharp.Editor.UnitTests.Protocol.Lsp.Files;

public sealed class GlobPatternTests
{
    [Theory(DisplayName = "Deve casar os padrões que o Roslyn registra")]
    [InlineData("{**/*.csproj,**/*.cs,**/*.editorconfig}", "Program.cs", true)]
    [InlineData("{**/*.csproj,**/*.cs,**/*.editorconfig}", "Orders/Order.cs", true)]
    [InlineData("{**/*.csproj,**/*.cs,**/*.editorconfig}", "src/.editorconfig", true)]
    [InlineData("{**/*.csproj,**/*.cs,**/*.editorconfig}", "Orders/Order.csx", false)]
    [InlineData("*.dll", "Analyzer.dll", true)]
    [InlineData("*.dll", "sub/Analyzer.dll", false)]
    [InlineData("**/*.dll", "a/b/c.dll", true)]
    [InlineData("file?.[ct]s", "file1.cs", true)]
    [InlineData("file?.[!ct]s", "file1.cs", false)]
    [Trait("Category", "Success")]
    public void IsMatch_RoslynPatterns_ShouldMatchExpectedPaths(string pattern, string path, bool expected)
    {
        // Act & Assert
        new GlobPattern(pattern).IsMatch(path).ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve marcar como recursivo só o padrão que alcança subpastas")]
    [Trait("Category", "Success")]
    public void IsRecursive_ShouldDependOnPattern()
    {
        // Act & Assert
        new GlobPattern("*.csproj").IsRecursive.ShouldBeFalse();
        new GlobPattern("{**/*.cs}").IsRecursive.ShouldBeTrue();
    }
}