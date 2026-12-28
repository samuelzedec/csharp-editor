using Csharp.Editor.Core.Testing;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Protocol.Dotnet;
using Csharp.Editor.Testing.Projects;

namespace Csharp.Editor.IntegrationTests.Testing;

/// <summary>Build e separação dos projetos de teste da <c>TestSolution</c> (ver <c>EXPECTED.md</c>).</summary>
[Collection(TestRunnerCollection.Name)]
public sealed class TestProjectsTests
{
    [Fact(DisplayName = "Deve compilar a TestSolution e separar os projetos MTP e VSTest pelo MSBuild")]
    [Trait("Category", "Success")]
    public async Task TestSolution_BuildAndLocate_ShouldClassifyEachProject()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var workspace = SampleWorkspace.Copy("TestSolution");
        List<BuildProgress> progress = [];
        var projects = Directory.EnumerateFiles(workspace.Root, "*.csproj", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToList();

        // Act
        var build = await new SolutionBuilder().BuildAsync(workspace.PathOf("TestSolution.slnx"), progress.Add, cancellationToken);
        var located = await new TestProjectLocator().FindAsync(projects, cancellationToken);

        // Assert
        build.IsSuccess.ShouldBeTrue(build.IsFailure ? build.Error.Message : null);
        progress.Count.ShouldBe(5);
        located.Select(project => (project.Name, project.Platform)).ShouldBe(
        [
            ("MSTest.Tests", TestPlatform.VSTest),
            ("NUnit.Tests", TestPlatform.VSTest),
            ("XunitV2.Tests", TestPlatform.VSTest),
            ("XunitV3.Tests", TestPlatform.TestingPlatform),
        ]);
        located.ShouldAllBe(project => File.Exists(project.TargetPath));
    }

    [Fact(DisplayName = "Deve falhar o build com o erro do compilador quando o código não compila")]
    [Trait("Category", "Failed")]
    public async Task TestSolution_CompileError_ShouldFailWithCompilerError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var workspace = SampleWorkspace.Copy("TestSolution");
        await File.WriteAllTextAsync(workspace.PathOf("src", "Calc", "Quebrado.cs"), "namespace Calc;\n\npublic static class Quebrado\n{\n    public static int Valor => naoExiste;\n}\n", cancellationToken);

        // Act
        var build = await new SolutionBuilder().BuildAsync(workspace.PathOf("TestSolution.slnx"), null, cancellationToken);

        // Assert
        build.IsFailure.ShouldBeTrue();
        build.Error.Message.ShouldContain("CS0103");
    }
}