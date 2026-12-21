using Csharp.Editor.App.Features.Explorer;

namespace Csharp.Editor.UnitTests.App.Features.Explorer;

public sealed class FileIconsTests
{
    [Theory(DisplayName = "Deve escolher o ícone do tema Symbols pelo nome ou pela extensão")]
    [InlineData("Program.cs", "csharp")]
    [InlineData("App.CSPROJ", "visual-studio")]
    [InlineData("Csharp.Editor.slnx", "visual-studio")]
    [InlineData("Directory.Build.props", "xml")]
    [InlineData("global.json", "brackets-yellow")]
    [InlineData(".gitignore", "git")]
    [InlineData(".editorconfig", "editorconfig")]
    [InlineData("README.md", "markdown")]
    [Trait("Category", "Success")]
    public void For_KnownFile_ShouldMapToSymbolsIcon(string name, string expected)
    {
        // Act
        var icon = FileIcons.For(name, isDirectory: false, isExpanded: false);

        // Assert
        icon.ShouldBe(expected);
    }

    [Theory(DisplayName = "Deve usar pasta aberta ou fechada conforme a expansão")]
    [InlineData(false, FileIcons.Folder)]
    [InlineData(true, FileIcons.FolderOpen)]
    [Trait("Category", "Success")]
    public void For_Directory_ShouldReflectExpansion(bool expanded, string expected)
    {
        // Act
        var icon = FileIcons.For(new Faker().Lorem.Word(), isDirectory: true, expanded);

        // Assert
        icon.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve usar o ícone de documento quando a extensão for desconhecida")]
    [Trait("Category", "Failed")]
    public void For_UnknownExtension_ShouldUseDefault()
    {
        // Act
        var icon = FileIcons.For($"{new Faker().Lorem.Word()}.qwerty", isDirectory: false, isExpanded: false);

        // Assert
        icon.ShouldBe(FileIcons.Default);
    }
}
