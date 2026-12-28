using Csharp.Editor.App.Features.Running;
using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Protocol.Dotnet;
using Csharp.Editor.UnitTests.App.Features.Shell;
using Csharp.Editor.UnitTests.Testing;

namespace Csharp.Editor.UnitTests.App.Features.Running;

public sealed class BuildRunnerTests
{
    private static BuildRunner Runner(IDotnetCli cli) => new(new SolutionBuilder(cli), new ShellHarness.InlineDispatcher());

    [Fact(DisplayName = "Deve compilar, mostrar o progresso e entregar os avisos do build bem-sucedido")]
    [Trait("Category", "Success")]
    public async Task BuildAsync_Success_ShouldReportProgressAndDiagnostics()
    {
        // Arrange
        var runner = Runner(new FakeDotnetCli(_ => new DotnetCommandResult(0,
        [
            "  Hello.Lib -> /s/src/Hello.Lib/bin/Debug/net11.0/Hello.Lib.dll",
            "/s/src/Hello.Lib/Greeting.cs(4,13): warning CS0168: The variable 'e' is declared but never used [/s/src/Hello.Lib/Hello.Lib.csproj]",
        ])));
        List<string?> progress = [];
        runner.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(BuildRunner.ProgressText))
                progress.Add(runner.ProgressText);
        };
        (IReadOnlyList<EditorDiagnostic> Diagnostics, bool Succeeded)? finished = null;
        runner.Finished += (diagnostics, succeeded) => finished = (diagnostics, succeeded);

        // Act
        var outcome = await runner.BuildAsync("/s/RunSolution.slnx", "a solução");

        // Assert
        outcome.ShouldBe(BuildOutcome.Succeeded);
        progress.ShouldBe(["Compilando a solução…", "Compilando a solução: 1 projeto (Hello.Lib)", null]);
        finished.ShouldNotBeNull().Succeeded.ShouldBeTrue();
        finished.Value.Diagnostics.ShouldHaveSingleItem().Code.ShouldBe("CS0168");
        runner.IsBuilding.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve falhar com os erros do build")]
    [Trait("Category", "Failed")]
    public async Task BuildAsync_Error_ShouldFail()
    {
        // Arrange
        var runner = Runner(new FakeDotnetCli(_ => new DotnetCommandResult(1,
        [
            "/s/src/Hello.Console/Program.cs(3,1): error CS1002: ; expected [/s/src/Hello.Console/Hello.Console.csproj]",
        ])));
        bool? succeeded = null;
        runner.Finished += (_, value) => succeeded = value;

        // Act
        var outcome = await runner.BuildAsync("/s/src/Hello.Console/Hello.Console.csproj", "Hello.Console");

        // Assert
        outcome.ShouldBe(BuildOutcome.Failed);
        succeeded.ShouldBe(false);
    }

    [Fact(DisplayName = "Deve parar sem entregar diagnostics quando o build é cancelado")]
    [Trait("Category", "Failed")]
    public async Task Cancel_WhileBuilding_ShouldReturnCanceled()
    {
        // Arrange
        var cli = new BlockingDotnetCli();
        var runner = Runner(cli);
        var finished = 0;
        runner.Finished += (_, _) => finished++;
        var build = runner.BuildAsync("/s/RunSolution.slnx", "a solução");
        await cli.Started;

        // Act
        var busy = runner.IsBuilding;
        var second = await runner.BuildAsync("/s/RunSolution.slnx", "a solução");
        runner.Cancel();
        var outcome = await build;

        // Assert
        busy.ShouldBeTrue();
        second.ShouldBe(BuildOutcome.Canceled);
        outcome.ShouldBe(BuildOutcome.Canceled);
        finished.ShouldBe(0);
        runner.ProgressText.ShouldBeNull();
    }

    /// <summary><c>dotnet build</c> que só termina quando cancelado.</summary>
    private sealed class BlockingDotnetCli : IDotnetCli
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Started => _started.Task;

        public async Task<DotnetCommandResult> RunAsync(IReadOnlyList<string> arguments, string workingDirectory, Action<string>? onLine, CancellationToken cancellationToken)
        {
            _started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new DotnetCommandResult(0, []);
        }
    }
}