using Csharp.Editor.App.Features.Explorer;
using Csharp.Editor.App.Features.Terminal;

namespace Csharp.Editor.UnitTests.App.Features.Explorer;

public sealed class ExplorerFilesTests
{
    [Theory(DisplayName = "Deve selecionar o item no gerenciador de arquivos de cada sistema")]
    [Trait("Category", "Success")]
    [InlineData("MacOS", false, "open", "-R|/repo/src/Order.cs")]
    [InlineData("Windows", false, "explorer.exe", "/select,/repo/src/Order.cs")]
    [InlineData("Linux", false, "xdg-open", "/repo/src")]
    [InlineData("Linux", true, "xdg-open", "/repo/src/Order.cs")]
    public void RevealCommand_Platform_ShouldPointToItem(string platform, bool isDirectory, string fileName, string arguments)
    {
        // Act
        var command = ExplorerFiles.RevealCommand(Enum.Parse<TerminalPlatform>(platform), "/repo/src/Order.cs", isDirectory);

        // Assert
        command.FileName.ShouldBe(fileName);
        string.Join('|', command.ArgumentList).ShouldBe(arguments);
        command.UseShellExecute.ShouldBeFalse();
    }

    [Theory(DisplayName = "Deve dar ao menu o nome do gerenciador de arquivos do sistema")]
    [Trait("Category", "Success")]
    [InlineData("MacOS", "Mostrar no Finder")]
    [InlineData("Windows", "Mostrar no Explorador de Arquivos")]
    [InlineData("Linux", "Abrir no gerenciador de arquivos")]
    public void RevealTitle_Platform_ShouldNameFileManager(string platform, string expected)
    {
        // Act
        var title = ExplorerFiles.RevealTitle(Enum.Parse<TerminalPlatform>(platform));

        // Assert
        title.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve aceitar o nome com espaços nas pontas, já aparado")]
    [Trait("Category", "Success")]
    public void Validate_PaddedName_ShouldTrim()
    {
        // Arrange
        var directory = Path.GetTempPath();
        var name = $"  novo-{Guid.NewGuid():N}.cs ";

        // Act
        var path = ExplorerFiles.Validate(directory, name);

        // Assert
        path.Value.ShouldBe(Path.Combine(directory, name.Trim()));
    }
}