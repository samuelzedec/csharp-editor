using Csharp.Editor.App.Features.Explorer;

namespace Csharp.Editor.UnitTests.App.Features.Explorer;

public sealed class FileIconsTests
{
    [Theory(DisplayName = "Deve escolher o ícone do tema Symbols pelo nome ou pela extensão")]
    [InlineData("Program.cs", "csharp")]
    [InlineData("App.CSPROJ", "net-csproj")]
    [InlineData("Csharp.Editor.slnx", "visual-studio")]
    [InlineData("Directory.Build.props", "net-msbuild")]
    [InlineData("Sample.Domain.csproj", "net-csproj")]
    [InlineData(".terraform.lock.hcl", "terraform")]
    [InlineData("terraform.tfstate.backup", "terraform")]
    [InlineData("terraform.tfvars.example", "terraform")]
    [InlineData("dados.json.bak", "brackets-yellow")]
    [InlineData("global.json", "net-sdk")]
    [InlineData("appsettings.Development.json", "gear")]
    [InlineData("Directory.Packages.props", "net-package")]
    [InlineData("Sample.Domain.nupkg", "net-package")]
    [InlineData("MainWindow.axaml", "code-purple")]
    [InlineData("types.d.ts", "ts-types")]
    [InlineData("package.json", "node")]
    [InlineData(".gitignore", "git")]
    [InlineData(".editorconfig", "editorconfig")]
    [InlineData("README.md", "readme")]
    [InlineData("notes.md", "markdown")]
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
        var icon = FileIcons.For($"zz{new Faker().Random.AlphaNumeric(10)}", isDirectory: true, expanded);

        // Assert
        icon.ShouldBe(expected);
    }

    [Theory(DisplayName = "Deve usar o ícone da pasta pelo nome")]
    [InlineData("src", "folder-orange-code")]
    [InlineData("tests", "folder-red-code")]
    [InlineData("samples", "folder-yellow-code")]
    [InlineData("Properties", "folder-config")]
    [Trait("Category", "Success")]
    public void For_KnownFolder_ShouldMapByName(string name, string expected)
    {
        // Act
        var icon = FileIcons.For(name, isDirectory: true, isExpanded: true);

        // Assert
        icon.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve usar o ícone de documento quando a extensão for desconhecida")]
    [Trait("Category", "Failed")]
    public void For_UnknownExtension_ShouldUseDefault()
    {
        // Act
        var icon = FileIcons.For($"zz{new Faker().Random.AlphaNumeric(10)}.qwerty", isDirectory: false, isExpanded: false);

        // Assert
        icon.ShouldBe(FileIcons.Default);
    }
}