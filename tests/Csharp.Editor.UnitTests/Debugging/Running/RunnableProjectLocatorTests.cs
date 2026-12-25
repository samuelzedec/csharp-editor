using Csharp.Editor.Debugging.Running;
using Csharp.Editor.Protocol.Dotnet;
using Csharp.Editor.UnitTests.Testing;

namespace Csharp.Editor.UnitTests.Debugging.Running;

public sealed class RunnableProjectLocatorTests
{
    private static DotnetCommandResult Properties(string outputType = "Exe", string isTest = "", string isMtp = "", string framework = "net11.0", string frameworks = "", string name = "X", string web = "") =>
        new(0, ["{", "  \"Properties\": {", $"    \"OutputType\": \"{outputType}\",", $"    \"IsTestProject\": \"{isTest}\",",
            $"    \"IsTestingPlatformApplication\": \"{isMtp}\",", $"    \"TargetFramework\": \"{framework}\",", $"    \"TargetFrameworks\": \"{frameworks}\",",
            $"    \"MSBuildProjectName\": \"{name}\",", $"    \"UsingMicrosoftNETSdkWeb\": \"{web}\"", "  }", "}"]);

    private static string ProjectOf(IReadOnlyList<string> arguments) => Path.GetFileNameWithoutExtension(arguments[1]);

    [Fact(DisplayName = "Deve achar Exe e WinExe e ignorar bibliotecas e projetos de teste, mantendo a ordem")]
    [Trait("Category", "Success")]
    public async Task FindAsync_MixedProjects_ShouldKeepOnlyExecutables()
    {
        // Arrange
        var cli = new FakeDotnetCli(arguments => ProjectOf(arguments) switch
        {
            "Api" => Properties(name: "Api", web: "true"),
            "Desktop" => Properties(outputType: "WinExe", name: "Desktop"),
            "Lib" => Properties(outputType: "Library", name: "Lib"),
            "Mtp" => Properties(isTest: "true", isMtp: "true", name: "Mtp"),
            _ => Properties(isTest: "true", name: "Vstest"),
        });
        var locator = new RunnableProjectLocator(cli);

        // Act
        var projects = await locator.FindAsync(null, ["/s/Api/Api.csproj", "/s/Lib/Lib.csproj", "/s/Mtp/Mtp.csproj", "/s/Vstest/Vstest.csproj", "/s/Desktop/Desktop.csproj"], TestContext.Current.CancellationToken);

        // Assert
        projects.Select(project => (project.Name, project.IsWeb)).ShouldBe([("Api", true), ("Desktop", false)]);
        cli.Calls.ShouldAllBe(arguments => arguments[0] == "msbuild" && arguments.Contains("-getProperty:OutputType"));
    }

    [Fact(DisplayName = "Deve listar um framework por item quando o projeto tem vários")]
    [Trait("Category", "Success")]
    public async Task FindAsync_MultiTargetProject_ShouldListFrameworks()
    {
        // Arrange
        var cli = new FakeDotnetCli(_ => Properties(framework: "", frameworks: "net11.0; net10.0", name: "Multi"));
        var locator = new RunnableProjectLocator(cli);

        // Act
        var projects = await locator.FindAsync(null, ["/s/Multi/Multi.csproj"], TestContext.Current.CancellationToken);

        // Assert
        projects.ShouldHaveSingleItem().TargetFrameworks.ShouldBe(["net11.0", "net10.0"]);
    }

    [Fact(DisplayName = "Deve avaliar os projetos que o dotnet sln list devolve quando há solução")]
    [Trait("Category", "Success")]
    public async Task FindAsync_Solution_ShouldEvaluateListedProjects()
    {
        // Arrange
        var cli = new FakeDotnetCli(arguments => arguments[0] == "sln"
            ? new DotnetCommandResult(0, ["Project(s)", "----------", "src/Console/Console.csproj"])
            : Properties(name: "Console"));
        var locator = new RunnableProjectLocator(cli);

        // Act
        var projects = await locator.FindAsync("/s/App.slnx", [], TestContext.Current.CancellationToken);

        // Assert
        projects.ShouldHaveSingleItem().ProjectPath.ShouldEndWith(Path.Combine("src", "Console", "Console.csproj"));
    }

    [Fact(DisplayName = "Deve deixar de fora o projeto que o MSBuild não consegue avaliar")]
    [Trait("Category", "Failed")]
    public async Task FindAsync_EvaluationFails_ShouldSkipProject()
    {
        // Arrange
        var cli = new FakeDotnetCli(arguments => ProjectOf(arguments) == "Quebrado"
            ? new DotnetCommandResult(1, ["error MSB4025: The project file could not be loaded."])
            : Properties(name: "Bom"));
        var locator = new RunnableProjectLocator(cli);

        // Act
        var projects = await locator.FindAsync(null, ["/s/Quebrado/Quebrado.csproj", "/s/Bom/Bom.csproj"], TestContext.Current.CancellationToken);

        // Assert
        projects.ShouldHaveSingleItem().Name.ShouldBe("Bom");
    }

    [Fact(DisplayName = "Não deve achar nada quando o dotnet sln list falha")]
    [Trait("Category", "Failed")]
    public async Task FindAsync_SolutionListFails_ShouldReturnEmpty()
    {
        // Arrange
        var cli = new FakeDotnetCli(_ => new DotnetCommandResult(1, ["Could not find solution"]));
        var locator = new RunnableProjectLocator(cli);

        // Act
        var projects = await locator.FindAsync("/s/App.slnx", [], TestContext.Current.CancellationToken);

        // Assert
        projects.ShouldBeEmpty();
    }
}