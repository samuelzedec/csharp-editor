using Csharp.Editor.Core.Testing;
using Csharp.Editor.Protocol.Dotnet;
using Csharp.Editor.Testing.Projects;

namespace Csharp.Editor.UnitTests.Testing;

public sealed class TestProjectLocatorTests
{
    private static DotnetCommandResult Properties(string isTest = "", string isMtp = "", string targetPath = "/out/X.dll", string frameworks = "", string name = "X") =>
        new(0, ["{", "  \"Properties\": {", $"    \"IsTestProject\": \"{isTest}\",", $"    \"IsTestingPlatformApplication\": \"{isMtp}\",",
            $"    \"TargetPath\": \"{targetPath}\",", $"    \"TargetFrameworks\": \"{frameworks}\",", $"    \"MSBuildProjectName\": \"{name}\"", "  }", "}"]);

    private static string ProjectOf(IReadOnlyList<string> arguments) => Path.GetFileNameWithoutExtension(arguments[1]);

    [Fact(DisplayName = "Deve classificar MTP, VSTest e ignorar o que não é projeto de teste, mantendo a ordem")]
    [Trait("Category", "Success")]
    public async Task FindAsync_MixedProjects_ShouldClassifyByMsBuildProperties()
    {
        // Arrange
        var cli = new FakeDotnetCli(arguments => ProjectOf(arguments) switch
        {
            "Mtp" => Properties(isMtp: "true", targetPath: "/out/Mtp.dll", name: "Mtp"),
            "Vstest" => Properties(isTest: "true", isMtp: "false", targetPath: "/out/Vstest.dll", name: "Vstest"),
            _ => Properties(name: "Lib"),
        });
        var locator = new TestProjectLocator(cli);

        // Act
        var projects = await locator.FindAsync(["/s/Mtp/Mtp.csproj", "/s/Lib/Lib.csproj", "/s/Vstest/Vstest.csproj"], TestContext.Current.CancellationToken);

        // Assert
        projects.Select(project => (project.Name, project.Platform, project.TargetPath)).ShouldBe(
        [
            ("Mtp", TestPlatform.TestingPlatform, "/out/Mtp.dll"),
            ("Vstest", TestPlatform.VSTest, "/out/Vstest.dll"),
        ]);
        cli.Calls.ShouldAllBe(arguments => arguments[0] == "msbuild" && arguments.Contains("-getProperty:IsTestingPlatformApplication"));
    }

    [Fact(DisplayName = "Deve avaliar de novo com o primeiro framework quando o projeto tem vários")]
    [Trait("Category", "Success")]
    public async Task FindAsync_MultiTargetProject_ShouldUseFirstFramework()
    {
        // Arrange
        var cli = new FakeDotnetCli(arguments => arguments.Contains("-p:TargetFramework=net11.0")
            ? Properties(isTest: "true", targetPath: "/out/net11.0/Multi.dll", name: "Multi")
            : Properties(isTest: "true", targetPath: "", frameworks: "net11.0;net10.0", name: "Multi"));
        var locator = new TestProjectLocator(cli);

        // Act
        var projects = await locator.FindAsync(["/s/Multi/Multi.csproj"], TestContext.Current.CancellationToken);

        // Assert
        projects.ShouldHaveSingleItem().TargetPath.ShouldBe("/out/net11.0/Multi.dll");
        cli.Calls.Count.ShouldBe(2);
    }

    [Fact(DisplayName = "Deve deixar de fora o projeto que o MSBuild não consegue avaliar")]
    [Trait("Category", "Failed")]
    public async Task FindAsync_EvaluationFails_ShouldSkipProject()
    {
        // Arrange
        var cli = new FakeDotnetCli(arguments => ProjectOf(arguments) == "Quebrado"
            ? new DotnetCommandResult(1, ["error MSB4025: The project file could not be loaded."])
            : Properties(isTest: "true", name: "Bom"));
        var locator = new TestProjectLocator(cli);

        // Act
        var projects = await locator.FindAsync(["/s/Quebrado/Quebrado.csproj", "/s/Bom/Bom.csproj"], TestContext.Current.CancellationToken);

        // Assert
        projects.ShouldHaveSingleItem().Name.ShouldBe("Bom");
    }
}