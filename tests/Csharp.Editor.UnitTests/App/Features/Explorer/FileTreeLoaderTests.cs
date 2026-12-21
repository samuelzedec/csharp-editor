using Csharp.Editor.App.Features.Explorer;

namespace Csharp.Editor.UnitTests.App.Features.Explorer;

public sealed class FileTreeLoaderTests
{
    [Theory(DisplayName = "Deve aninhar o arquivo sob o pai pelo nome quando o pai existir")]
    [InlineData("MainWindow.axaml.cs", "MainWindow.axaml")]
    [InlineData("appsettings.Development.json", "appsettings.json")]
    [InlineData("Index.cshtml.cs", "Index.cshtml")]
    [Trait("Category", "Success")]
    public void FindNestingParent_ParentPresent_ShouldReturnParent(string fileName, string expected)
    {
        // Arrange
        HashSet<string> siblings = ["MainWindow.axaml", "appsettings.json", "Index.cshtml", fileName];

        // Act
        var parent = FileTreeLoader.FindNestingParent(fileName, siblings);

        // Assert
        parent.ShouldBe(expected);
    }

    [Theory(DisplayName = "Não deve aninhar quando o pai não existir ou o nome não tiver o padrão")]
    [InlineData("Program.cs")]
    [InlineData("appsettings.Development.json")]
    [InlineData(".gitignore")]
    [InlineData("Sample.Domain.csproj")]
    [Trait("Category", "Failed")]
    public void FindNestingParent_NoParent_ShouldReturnNull(string fileName)
    {
        // Arrange
        HashSet<string> siblings = ["Program.cs", ".gitignore", "Sample.Domain.csproj", fileName];

        // Act
        var parent = FileTreeLoader.FindNestingParent(fileName, siblings);

        // Assert
        parent.ShouldBeNull();
    }
}