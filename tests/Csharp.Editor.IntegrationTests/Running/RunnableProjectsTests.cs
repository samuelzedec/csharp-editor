using Csharp.Editor.Core.Running;
using Csharp.Editor.Debugging.Running;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Protocol.Dotnet;

namespace Csharp.Editor.IntegrationTests.Running;

/// <summary>Projetos executáveis e perfis da <c>RunSolution</c> pelo MSBuild real (ver <c>EXPECTED.md</c>).</summary>
public sealed class RunnableProjectsTests
{
    [Fact(DisplayName = "Deve achar os executáveis, os frameworks e os perfis Project da RunSolution depois do restore")]
    [Trait("Category", "Success")]
    public async Task RunSolution_AfterRestore_ShouldListRunConfigurations()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var workspace = SampleWorkspace.Copy("RunSolution");
        var solution = workspace.PathOf("RunSolution.slnx");
        var restore = await new DotnetCli().RunAsync(["restore", solution], workspace.Root, onLine: null, cancellationToken);

        // Act
        var projects = await new RunnableProjectLocator().FindAsync(solution, [], cancellationToken);

        // Assert
        restore.ExitCode.ShouldBe(0, string.Join('\n', restore.Output));
        projects.Select(project => (project.Name, project.IsWeb)).ShouldBe(
            [("Hello.Console", false), ("Hello.Multi", false), ("Hello.Web", true)]);
        RunConfiguration.From(projects).Select(configuration => configuration.DisplayName).ShouldBe(
            ["Hello.Console", "Hello.Multi (net11.0)", "Hello.Multi (net10.0)", "Hello.Web: http", "Hello.Web: https"]);
        var https = projects[2].Profiles[1];
        https.ApplicationUrl.ShouldBe("https://localhost:7180;http://localhost:5180");
        https.EnvironmentVariables["ASPNETCORE_ENVIRONMENT"].ShouldBe("Development");
    }

    [Fact(DisplayName = "Deve ver o projeto de teste como executável antes do restore, porque o pacote é quem o marca como teste")]
    [Trait("Category", "Failed")]
    public async Task RunSolution_BeforeRestore_ShouldIncludeTestProject()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var workspace = SampleWorkspace.Copy("RunSolution");

        // Act
        var projects = await new RunnableProjectLocator().FindAsync(workspace.PathOf("RunSolution.slnx"), [], cancellationToken);

        // Assert
        projects.Select(project => project.Name).ShouldContain("Hello.Tests");
    }
}