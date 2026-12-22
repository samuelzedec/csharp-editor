using Csharp.Editor.Protocol.Agent;

namespace Csharp.Editor.UnitTests.Protocol.Agent;

public sealed class ClaudeLocatorTests
{
    private const string Home = "/home/ana";

    [Fact(DisplayName = "Deve preferir o caminho configurado")]
    [Trait("Category", "Success")]
    public void Find_ConfiguredPath_ShouldWin()
    {
        // Act
        var result = ClaudeLocator.Find("/opt/claude", "/usr/bin", Home, isWindows: false, _ => true);

        // Assert
        result.Value.ShouldBe("/opt/claude");
    }

    [Fact(DisplayName = "Deve achar na instalação padrão quando o PATH não tiver a pasta")]
    [Trait("Category", "Success")]
    public void Find_NotInPath_ShouldUseKnownDirectory()
    {
        // Arrange
        var installed = Path.Combine(Home, ".local", "bin", "claude");

        // Act
        var result = ClaudeLocator.Find(null, "/usr/bin:/bin", Home, isWindows: false, path => path == installed);

        // Assert
        result.Value.ShouldBe(installed);
    }

    [Theory(DisplayName = "Deve falhar com NotFound quando não existir")]
    [Trait("Category", "Failed")]
    [InlineData(null)]
    [InlineData("/nao/existe")]
    public void Find_Missing_ShouldFail(string? configured)
    {
        // Act
        var result = ClaudeLocator.Find(configured, "/usr/bin", Home, isWindows: false, _ => false);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(ClaudeCodes.NotFound);
    }
}