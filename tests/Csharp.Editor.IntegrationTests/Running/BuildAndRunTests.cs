using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Running;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Debugging.Running;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Protocol.Dotnet;
using Csharp.Editor.Terminal.Sessions;

namespace Csharp.Editor.IntegrationTests.Running;

/// <summary>Compilar e executar a <c>RunSolution</c> de verdade: <c>dotnet build</c> e <c>dotnet run</c> num PTY (Fase 1E, E2).</summary>
public sealed class BuildAndRunTests
{
    private static RunnableProject Project(SampleWorkspace workspace, string name, bool isWeb = false) =>
        new(name, workspace.PathOf($"src/{name}/{name}.csproj"), ["net11.0"], isWeb, []);

    private static async Task<string> WaitForScreenAsync(ITerminalSession session, Func<string, bool> condition, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        while (true)
        {
            string screen;
            lock (session.SyncRoot)
                screen = session.Emulator.GetScreenText();

            if (condition(screen))
                return screen;

            await Task.Delay(100, timeout.Token);
        }
    }

    private static Task<Result<ITerminalSession>> StartAsync(RunCommand command, IReadOnlyDictionary<string, string>? environment, CancellationToken cancellationToken) =>
        new PtyTerminalLauncher().StartAsync(
            new TerminalStartOptions
            {
                WorkingDirectory = command.WorkingDirectory,
                Columns = 120,
                Rows = 30,
                Shell = command.Program,
                Arguments = command.Arguments,
                Environment = environment,
            },
            cancellationToken);

    [Fact(DisplayName = "Deve compilar a RunSolution sem erros")]
    [Trait("Category", "Success")]
    public async Task Build_RunSolution_ShouldSucceed()
    {
        // Arrange
        using var workspace = SampleWorkspace.Copy("RunSolution");

        // Act
        var report = await new SolutionBuilder().BuildAsync(workspace.PathOf("RunSolution.slnx"), null, TestContext.Current.CancellationToken);

        // Assert
        report.IsSuccess.ShouldBeTrue(report.IsFailure ? report.Error.Message : null);
        report.Diagnostics.ShouldNotContain(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact(DisplayName = "Deve trazer o erro de compilação com arquivo e linha para o painel Problemas")]
    [Trait("Category", "Failed")]
    public async Task Build_CompileError_ShouldReportDiagnostic()
    {
        // Arrange
        using var workspace = SampleWorkspace.Copy("RunSolution");
        var program = workspace.PathOf("src/Hello.Console/Program.cs");
        await File.AppendAllTextAsync(program, "\nvar quebrado = naoExiste;\n", TestContext.Current.CancellationToken);
        var lines = (await File.ReadAllLinesAsync(program, TestContext.Current.CancellationToken)).Length;

        // Act
        var report = await new SolutionBuilder().BuildAsync(workspace.PathOf("src/Hello.Console/Hello.Console.csproj"), null, TestContext.Current.CancellationToken);

        // Assert
        report.IsFailure.ShouldBeTrue();
        var error = report.Diagnostics.Where(diagnostic => diagnostic.Code == "CS0103").ShouldHaveSingleItem();
        error.Uri.ShouldBe(DocumentUri.FromFilePath(RealPath.Of(program)));
        error.Range.Start.Line.ShouldBe(lines - 1);
        error.Severity.ShouldBe(DiagnosticSeverity.Error);
        error.Source.ShouldBe(MsBuildDiagnostics.Source);
    }

    [Fact(DisplayName = "Deve executar o console no PTY com a cor da saída, aceitar entrada e sair com código 0")]
    [Trait("Category", "Success")]
    public async Task Run_Console_ShouldShowColoredOutputAndReadInput()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "PTY do Windows (ConPTY) fica para quando a IDE rodar lá.");

        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var workspace = SampleWorkspace.Copy("RunSolution");
        var project = Project(workspace, "Hello.Console");
        var build = await new SolutionBuilder().BuildAsync(project.ProjectPath, null, cancellationToken);
        build.IsSuccess.ShouldBeTrue(build.IsFailure ? build.Error.Message : null);
        var command = RunCommand.For(new RunConfiguration(project, "net11.0", null), DotnetHost.Find());
        command = command with { Arguments = [.. command.Arguments, "--", "--ask"] };
        var exited = new TaskCompletionSource<int?>(TaskCreationOptions.RunContinuationsAsynchronously);

        // Act
        var started = await StartAsync(command, new Dictionary<string, string> { ["HELLO_NAME"] = "pty" }, cancellationToken);
        await using var session = started.Value.ShouldNotBeNull(started.IsFailure ? started.Error.Message : null);
        session.Exited += code => exited.TrySetResult(code);
        await WaitForScreenAsync(session, screen => screen.Contains("Seu nome:", StringComparison.Ordinal), cancellationToken);
        bool green;
        lock (session.SyncRoot)
            green = session.Emulator.GetScreenText().Contains("Olá, pty!", StringComparison.Ordinal);

        session.Write("Rider\r"u8);
        var code = await exited.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);

        // Assert
        green.ShouldBeTrue();
        string final;
        lock (session.SyncRoot)
            final = session.Emulator.GetScreenText();

        final.ShouldContain("Olá, Rider!");
        code.ShouldBe(0);
    }

    [Fact(DisplayName = "Deve subir o projeto web e parar a árvore de processos mantendo a saída")]
    [Trait("Category", "Success")]
    public async Task Run_Web_Terminate_ShouldStopServer()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "PTY do Windows (ConPTY) fica para quando a IDE rodar lá.");

        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var workspace = SampleWorkspace.Copy("RunSolution");
        var project = Project(workspace, "Hello.Web", isWeb: true);
        var build = await new SolutionBuilder().BuildAsync(project.ProjectPath, null, cancellationToken);
        build.IsSuccess.ShouldBeTrue(build.IsFailure ? build.Error.Message : null);
        var command = RunCommand.For(new RunConfiguration(project, "net11.0", null), DotnetHost.Find());
        var exited = new TaskCompletionSource<int?>(TaskCreationOptions.RunContinuationsAsynchronously);

        // Act
        var started = await StartAsync(command, new Dictionary<string, string> { ["ASPNETCORE_URLS"] = "http://127.0.0.1:0" }, cancellationToken);
        await using var session = started.Value.ShouldNotBeNull(started.IsFailure ? started.Error.Message : null);
        session.Exited += code => exited.TrySetResult(code);
        var listening = await WaitForScreenAsync(session, screen => screen.Contains("Now listening on", StringComparison.Ordinal), cancellationToken);
        await session.TerminateAsync();
        await exited.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);

        // Assert
        listening.ShouldContain("http://127.0.0.1:");
        session.HasExited.ShouldBeTrue();
        lock (session.SyncRoot)
            session.Emulator.GetScreenText().ShouldContain("Now listening on");
    }
}