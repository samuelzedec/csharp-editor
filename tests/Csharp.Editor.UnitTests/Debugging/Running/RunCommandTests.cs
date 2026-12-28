using Csharp.Editor.Core.Running;
using Csharp.Editor.Debugging.Running;

namespace Csharp.Editor.UnitTests.Debugging.Running;

public sealed class RunCommandTests
{
    private static readonly RunnableProject Web = new(
        "Hello.Web",
        "/s/src/Hello.Web/Hello.Web.csproj",
        ["net11.0"],
        IsWeb: true,
        [new LaunchProfile("https", null, new Dictionary<string, string>(), "https://localhost:7180")]);

    [Fact(DisplayName = "Deve executar com dotnet run sem build, no framework e no perfil escolhidos, na pasta do projeto")]
    [Trait("Category", "Success")]
    public void For_WithProfile_ShouldPassFrameworkAndProfile()
    {
        // Act
        var command = RunCommand.For(new RunConfiguration(Web, "net11.0", Web.Profiles[0]), "/usr/local/share/dotnet/dotnet");

        // Assert
        command.Program.ShouldBe("/usr/local/share/dotnet/dotnet");
        command.Arguments.ShouldBe(["run", "--project", "/s/src/Hello.Web/Hello.Web.csproj", "--no-build", "--framework", "net11.0", "--launch-profile", "https"]);
        command.WorkingDirectory.ShouldBe("/s/src/Hello.Web");
    }

    [Fact(DisplayName = "Deve desligar o perfil quando a configuração não tem um, para o dotnet run não escolher sozinho")]
    [Trait("Category", "Success")]
    public void For_WithoutProfile_ShouldDisableLaunchProfile()
    {
        // Act
        var command = RunCommand.For(new RunConfiguration(Web with { Profiles = [] }, "net10.0", null), "dotnet");

        // Assert
        command.Arguments.ShouldBe(["run", "--project", "/s/src/Hello.Web/Hello.Web.csproj", "--no-build", "--framework", "net10.0", "--no-launch-profile"]);
    }
}