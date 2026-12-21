using Csharp.Editor.Core.Workspace;
using Csharp.Editor.IntegrationTests.Fixtures;

namespace Csharp.Editor.IntegrationTests.Roslyn;

[Collection(LanguageServerCollection.Name)]
public sealed class HandshakeTests(LanguageServerFixture fixture)
{
    [Fact(DisplayName = "Deve abrir a SampleSolution e receber o fim de carga dos projetos")]
    [Trait("Category", "Success")]
    public async Task OpenAsync_SampleSolution_ShouldReachReady()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var workspace = SampleWorkspace.Copy("SampleSolution");
        await using var host = fixture.CreateHost();
        var loaded = new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.ProjectsInitialized += elapsed => loaded.TrySetResult(elapsed);

        // Act
        var opened = await host.OpenAsync(workspace.PathOf("SampleSolution.slnx"), cancellationToken);
        await FailWithTrace(() => loaded.Task.WaitAsync(LanguageServerFixture.LoadTimeout, cancellationToken));

        // Assert
        opened.IsSuccess.ShouldBeTrue(opened.Error?.Message);
        host.Status.ShouldBe(ServerStatus.Ready, fixture.TraceTail());
    }

    [Fact(DisplayName = "Deve voltar a Pronto quando o processo do servidor for morto")]
    [Trait("Category", "Failed")]
    public async Task ServerKilled_AfterReady_ShouldRestartAndReachReady()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var workspace = SampleWorkspace.Copy("SampleSolution");
        await using var host = fixture.CreateHost();
        var statuses = new List<ServerStatus>();
        await host.OpenAsync(workspace.PathOf("SampleSolution.slnx"), cancellationToken);
        await FailWithTrace(() => LanguageServerFixture.WaitForStatusAsync(host, ServerStatus.Ready, cancellationToken));
        host.StatusChanged += statuses.Add;
        var firstProcessId = host.ServerProcessId!.Value;

        // Act
        System.Diagnostics.Process.GetProcessById(firstProcessId).Kill(entireProcessTree: true);
        await FailWithTrace(() => LanguageServerFixture.WaitForStatusAsync(host, ServerStatus.Error, cancellationToken));
        await FailWithTrace(() => LanguageServerFixture.WaitForStatusAsync(host, ServerStatus.Ready, cancellationToken));

        // Assert
        statuses.ShouldContain(ServerStatus.Error);
        statuses[^1].ShouldBe(ServerStatus.Ready);
        host.ServerProcessId.ShouldNotBe(firstProcessId);
    }

    [Fact(DisplayName = "Deve falhar com NotFound quando o caminho da solução não existir")]
    [Trait("Category", "Failed")]
    public async Task OpenAsync_MissingPath_ShouldFailWithNotFound()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = fixture.CreateHost();
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "Nada.slnx");

        // Act
        var result = await host.OpenAsync(missing, cancellationToken);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(Csharp.Editor.Protocol.Roslyn.RoslynCodes.SolutionNotFound);
        host.Status.ShouldBe(ServerStatus.Stopped);
    }

    private async Task FailWithTrace(Func<Task> wait)
    {
        try
        {
            await wait();
        }
        catch (TimeoutException exception)
        {
            throw new TimeoutException($"{exception.Message}\n{fixture.TraceTail()}", exception);
        }
    }
}