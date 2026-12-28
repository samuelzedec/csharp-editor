using Csharp.Editor.Core.Testing;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Protocol.Dotnet;
using Csharp.Editor.Testing.Projects;

namespace Csharp.Editor.IntegrationTests.Testing;

/// <summary>Uma cópia compilada da <c>TestSolution</c>, com os projetos de teste já separados, para a coleção do runner.</summary>
public sealed class TestSolutionFixture : IAsyncLifetime
{
    private SampleWorkspace? _workspace;

    public IReadOnlyList<TestProject> Projects { get; private set; } = [];

    public TestProject Project(string name) => Projects.Single(project => project.Name == name);

    public async ValueTask InitializeAsync()
    {
        _workspace = SampleWorkspace.Copy("TestSolution");
        var build = await new SolutionBuilder().BuildAsync(_workspace.PathOf("TestSolution.slnx"), null, CancellationToken.None);
        if (build.IsFailure)
            throw new InvalidOperationException(build.Error.Message);

        var paths = Directory.EnumerateFiles(_workspace.Root, "*.csproj", SearchOption.AllDirectories).ToList();
        Projects = await new TestProjectLocator().FindAsync(paths, CancellationToken.None);
    }

    public ValueTask DisposeAsync()
    {
        _workspace?.Dispose();
        return ValueTask.CompletedTask;
    }
}