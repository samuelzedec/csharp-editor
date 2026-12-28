using Csharp.Editor.Protocol.Dotnet;

namespace Csharp.Editor.UnitTests.Protocol.Dotnet;

public sealed class DotnetHostTests
{
    private static readonly string Name = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";

    [Fact(DisplayName = "Deve usar o DOTNET_HOST_PATH quando ele aponta para um arquivo")]
    [Trait("Category", "Success")]
    public void Find_HostPath_ShouldWin()
    {
        // Act
        var found = DotnetHost.Find(name => name == "DOTNET_HOST_PATH" ? "/sdk/dotnet" : "/usr/bin", path => path == "/sdk/dotnet");

        // Assert
        found.ShouldBe("/sdk/dotnet");
    }

    [Fact(DisplayName = "Deve achar o dotnet na primeira pasta do PATH que o tem")]
    [Trait("Category", "Success")]
    public void Find_Path_ShouldReturnFirstMatch()
    {
        // Arrange
        var path = string.Join(Path.PathSeparator, "/vazio", "/usr/local/share/dotnet", "/usr/bin");
        var expected = Path.Combine("/usr/local/share/dotnet", Name);

        // Act
        var found = DotnetHost.Find(name => name == "PATH" ? path : null, candidate => candidate == expected || candidate == Path.Combine("/usr/bin", Name));

        // Assert
        found.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve devolver só o nome quando não acha o dotnet em lugar nenhum")]
    [Trait("Category", "Failed")]
    public void Find_Nothing_ShouldReturnName()
    {
        // Act
        var found = DotnetHost.Find(_ => null, _ => false);

        // Assert
        found.ShouldBe(Name);
    }
}