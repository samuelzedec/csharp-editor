using Csharp.Editor.Core.Running;
using Csharp.Editor.Debugging.Debugging;

namespace Csharp.Editor.UnitTests.Debugging.Debugging;

public sealed class DebugLaunchResolverTests
{
    private static RunConfiguration Configuration(LaunchProfile? profile) =>
        new(new RunnableProject("Hello.Web", "/s/src/Hello.Web/Hello.Web.csproj", ["net11.0"], IsWeb: true, profile is null ? [] : [profile]), "net11.0", profile);

    [Fact(DisplayName = "Deve depurar a dll com os argumentos, o ambiente e a URL do perfil")]
    [Trait("Category", "Success")]
    public void For_WithProfile_ShouldUseProfileArgumentsAndEnvironment()
    {
        // Arrange
        var profile = new LaunchProfile("http", "--port 5000 \"a b\"", new Dictionary<string, string> { ["ASPNETCORE_ENVIRONMENT"] = "Development" }, "http://localhost:5000");

        // Act
        var launch = DebugLaunchResolver.For(Configuration(profile), "/s/bin/Hello.Web.dll", "/s/src/Hello.Web");

        // Assert
        launch.Program.ShouldBe("/s/bin/Hello.Web.dll");
        launch.Arguments.ShouldBe(["--port", "5000", "a b"]);
        launch.WorkingDirectory.ShouldBe("/s/src/Hello.Web");
        launch.Environment.ShouldBe(new Dictionary<string, string> { ["ASPNETCORE_URLS"] = "http://localhost:5000", ["ASPNETCORE_ENVIRONMENT"] = "Development" }, ignoreOrder: true);
    }

    [Fact(DisplayName = "Deve deixar a variável do perfil valer sobre a URL da applicationUrl")]
    [Trait("Category", "Success")]
    public void For_ProfileDefinesUrls_ShouldKeepProfileValue()
    {
        // Arrange
        var profile = new LaunchProfile("http", null, new Dictionary<string, string> { ["ASPNETCORE_URLS"] = "http://127.0.0.1:0" }, "http://localhost:5000");

        // Act
        var launch = DebugLaunchResolver.For(Configuration(profile), "/s/bin/Hello.Web.dll", "/s");

        // Assert
        launch.Environment["ASPNETCORE_URLS"].ShouldBe("http://127.0.0.1:0");
    }

    [Fact(DisplayName = "Deve depurar sem argumentos nem ambiente quando não há perfil")]
    [Trait("Category", "Failed")]
    public void For_WithoutProfile_ShouldBeEmpty()
    {
        // Act
        var launch = DebugLaunchResolver.For(Configuration(null), "/s/bin/Hello.Web.dll", "/s");

        // Assert
        launch.Arguments.ShouldBeEmpty();
        launch.Environment.ShouldBeEmpty();
    }
}