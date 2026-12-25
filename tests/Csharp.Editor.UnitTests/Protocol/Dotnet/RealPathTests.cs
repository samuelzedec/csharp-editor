using Csharp.Editor.Protocol.Dotnet;

namespace Csharp.Editor.UnitTests.Protocol.Dotnet;

public sealed class RealPathTests
{
    [Fact(DisplayName = "Deve resolver o link simbólico de uma pasta no meio do caminho")]
    [Trait("Category", "Success")]
    public void Of_PathThroughSymlinkedDirectory_ShouldResolveToRealDirectory()
    {
        // Arrange
        var root = Directory.CreateTempSubdirectory("realpath-").FullName;
        try
        {
            var real = Directory.CreateDirectory(Path.Combine(root, "real"));
            File.WriteAllText(Path.Combine(real.FullName, "App.slnx"), "<Solution />");
            Directory.CreateSymbolicLink(Path.Combine(root, "link"), real.FullName);

            // Act
            var resolved = RealPath.Of(Path.Combine(root, "link", "App.slnx"));

            // Assert
            resolved.ShouldBe(Path.Combine(RealPath.Of(real.FullName), "App.slnx"));
            resolved.ShouldNotContain($"{Path.DirectorySeparatorChar}link{Path.DirectorySeparatorChar}");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact(DisplayName = "Deve devolver o caminho absoluto quando ele não existe")]
    [Trait("Category", "Success")]
    public void Of_MissingPath_ShouldReturnFullPath()
    {
        // Arrange
        var missing = Path.Combine(Path.GetTempPath(), $"nao-existe-{Guid.NewGuid():N}", "x.csproj");

        // Act
        var resolved = RealPath.Of(missing);

        // Assert
        Path.GetFileName(resolved).ShouldBe("x.csproj");
        Path.IsPathRooted(resolved).ShouldBeTrue();
    }
}