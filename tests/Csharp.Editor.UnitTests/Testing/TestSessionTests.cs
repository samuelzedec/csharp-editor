using System.Collections.Concurrent;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Testing;
using Csharp.Editor.Protocol.Dotnet;
using Csharp.Editor.Testing.Projects;
using Csharp.Editor.Testing.Session;

using NSubstitute;

using static Csharp.Editor.UnitTests.Testing.FakeTestRunner;

namespace Csharp.Editor.UnitTests.Testing;

public sealed class TestSessionTests
{
    private const string Solution = "/s/App.slnx";
    private const string ProjectA = "/s/tests/A/A.Tests.csproj";
    private const string ProjectB = "/s/tests/B/B.Tests.csproj";

    private readonly FakeTestRunner _mtp = new(TestPlatform.TestingPlatform);
    private readonly FakeTestRunner _vstest = new(TestPlatform.VSTest);
    private readonly ManualTimeProvider _time = new();
    private int _buildExitCode;

    public TestSessionTests()
    {
        _mtp.Discover = project => Result<IReadOnlyList<DiscoveredTest>>.Success([Test("a1", project.ProjectPath, "Primeiro"), Test("a2", project.ProjectPath, "Segundo")]);
        _vstest.Discover = project => Result<IReadOnlyList<DiscoveredTest>>.Success([Test("b1", project.ProjectPath)]);
    }

    private TestSession CreateSession()
    {
        var cli = new FakeDotnetCli(arguments => arguments[0] switch
        {
            "build" => new DotnetCommandResult(_buildExitCode, _buildExitCode == 0 ? ["  A.Tests -> /s/tests/A/bin/A.Tests.dll"] : ["/s/x.cs(1,1): error CS0103: nome não existe"]),
            "sln" => new DotnetCommandResult(0, ["Project(s)", "----------", "src/Lib/Lib.csproj", "tests/A/A.Tests.csproj", "tests/B/B.Tests.csproj"]),
            _ => new DotnetCommandResult(0, [Properties(arguments[1])]),
        });
        return new TestSession(new SolutionBuilder(cli), new TestProjectLocator(cli), [_mtp, _vstest], null, _time, TimeSpan.FromMilliseconds(100));
    }

    private static string Properties(string project) => Path.GetFileNameWithoutExtension(project) switch
    {
        "A.Tests" => """{"Properties":{"IsTestingPlatformApplication":"true","TargetPath":"/s/tests/A/bin/A.Tests.dll","MSBuildProjectName":"A.Tests"}}""",
        "B.Tests" => """{"Properties":{"IsTestProject":"true","TargetPath":"/s/tests/B/bin/B.Tests.dll","MSBuildProjectName":"B.Tests"}}""",
        _ => """{"Properties":{"TargetPath":"/s/src/Lib/bin/Lib.dll","MSBuildProjectName":"Lib"}}""",
    };

    [Fact(DisplayName = "Deve compilar, achar os projetos de teste da solução e descobrir cada um com o runner da sua plataforma")]
    [Trait("Category", "Success")]
    public async Task LoadAsync_Solution_ShouldBuildAndDiscoverPerPlatform()
    {
        // Arrange
        using var session = CreateSession();
        ConcurrentQueue<TestSessionActivity> activities = [];
        session.StatusChanged += status => activities.Enqueue(status.Activity);

        // Act
        var load = await session.LoadAsync(Solution, [], TestContext.Current.CancellationToken);

        // Assert
        load.IsSuccess.ShouldBeTrue();
        session.Trees.Select(tree => tree.DisplayName).ShouldBe(["A.Tests", "B.Tests"]);
        session.Trees[0].Tests().Select(test => test.Id).ShouldBe(["a1", "a2"]);
        session.Trees[1].Tests().Select(test => test.Id).ShouldBe(["b1"]);
        activities.Distinct().ShouldBe([TestSessionActivity.Building, TestSessionActivity.Discovering, TestSessionActivity.Idle]);
    }

    [Fact(DisplayName = "Deve devolver a falha do build sem descobrir nada")]
    [Trait("Category", "Failed")]
    public async Task LoadAsync_BuildFails_ShouldReturnBuildError()
    {
        // Arrange
        _buildExitCode = 1;
        using var session = CreateSession();

        // Act
        var load = await session.LoadAsync(Solution, [], TestContext.Current.CancellationToken);

        // Assert
        load.IsFailure.ShouldBeTrue();
        load.Error.Code.ShouldBe(SolutionBuilder.BuildFailedCode);
        session.Trees.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve entregar os erros do build que vem antes da descoberta, para o painel Problemas")]
    [Trait("Category", "Failed")]
    public async Task LoadAsync_BuildFails_ShouldRaiseBuildDiagnostics()
    {
        // Arrange
        _buildExitCode = 1;
        using var session = CreateSession();
        IReadOnlyList<Csharp.Editor.Core.Diagnostics.EditorDiagnostic>? diagnostics = null;
        session.BuildFinished += value => diagnostics = value;

        // Act
        await session.LoadAsync(Solution, [], TestContext.Current.CancellationToken);

        // Assert
        diagnostics.ShouldNotBeNull().ShouldHaveSingleItem().Code.ShouldBe("CS0103");
    }

    [Fact(DisplayName = "Deve manter os outros projetos quando a descoberta de um falha")]
    [Trait("Category", "Failed")]
    public async Task LoadAsync_OneDiscoveryFails_ShouldKeepTheOthers()
    {
        // Arrange
        _vstest.Discover = _ => Error.Unavailable("console não subiu");
        using var session = CreateSession();

        // Act
        var load = await session.LoadAsync(Solution, [], TestContext.Current.CancellationToken);

        // Assert
        load.IsSuccess.ShouldBeTrue();
        session.Trees[0].Tests().Count().ShouldBe(2);
        session.Trees[1].Tests().ShouldBeEmpty();
        session.DiscoveryErrors.ShouldHaveSingleItem().Message.ShouldBe("B.Tests: console não subiu");
    }

    [Fact(DisplayName = "Deve executar só o projeto do teste pedido, marcando como não executado o que não teve resultado")]
    [Trait("Category", "Success")]
    public async Task RunAsync_OneTest_ShouldRunOnlyItsProject()
    {
        // Arrange
        using var session = CreateSession();
        await session.LoadAsync(Solution, [], TestContext.Current.CancellationToken);
        _mtp.Run = (_, _, onResult, _) =>
        {
            onResult(new TestCaseResult("a2", TestOutcome.Running));
            onResult(new TestCaseResult("a2", TestOutcome.Passed));
            return Task.FromResult(Result.Success());
        };
        List<IReadOnlyList<TestCaseResult>> batches = [];
        session.ResultsReceived += batches.Add;

        // Act
        var run = await session.RunAsync(["a2"], TestContext.Current.CancellationToken);

        // Assert
        run.IsSuccess.ShouldBeTrue();
        _mtp.Runs.ShouldHaveSingleItem().Tests.ShouldNotBeNull().Select(test => test.Id).ShouldBe(["a2"]);
        _vstest.Runs.ShouldBeEmpty();
        batches.ShouldHaveSingleItem().ShouldBe([new TestCaseResult("a2", TestOutcome.Passed)]);
        session.ResultOf("a2")!.Outcome.ShouldBe(TestOutcome.Passed);
        session.ResultOf("a1").ShouldBeNull();
    }

    [Fact(DisplayName = "Deve depurar só o primeiro projeto dos testes pedidos, passando o debugger ao runner")]
    [Trait("Category", "Success")]
    public async Task DebugAsync_TestsOfTwoProjects_ShouldRunFirstWithDebugger()
    {
        // Arrange
        using var session = CreateSession();
        await session.LoadAsync(Solution, [], TestContext.Current.CancellationToken);
        var debugger = Substitute.For<ITestHostLauncher>();

        // Act
        var run = await session.DebugAsync(["a1", "b1"], debugger, TestContext.Current.CancellationToken);

        // Assert
        run.IsSuccess.ShouldBeTrue();
        _mtp.Runs.ShouldHaveSingleItem().Tests.ShouldNotBeNull().Select(test => test.Id).ShouldBe(["a1"]);
        _mtp.Debuggers.ShouldBe([debugger]);
        _vstest.Runs.ShouldBeEmpty();
        session.ResultOf("b1").ShouldBeNull();
    }

    [Fact(DisplayName = "Deve executar tudo pedindo cada projeto inteiro e reexecutar só os que falharam")]
    [Trait("Category", "Success")]
    public async Task RunFailedAsync_AfterRunAll_ShouldRunOnlyFailed()
    {
        // Arrange
        using var session = CreateSession();
        await session.LoadAsync(Solution, [], TestContext.Current.CancellationToken);
        _mtp.Run = (_, _, onResult, _) =>
        {
            onResult(new TestCaseResult("a1", TestOutcome.Failed, ErrorMessage: "esperado 6"));
            onResult(new TestCaseResult("a2", TestOutcome.Passed));
            return Task.FromResult(Result.Success());
        };
        await session.RunAllAsync(TestContext.Current.CancellationToken);

        // Act
        var run = await session.RunFailedAsync(TestContext.Current.CancellationToken);

        // Assert
        run.IsSuccess.ShouldBeTrue();
        _mtp.Runs.Count.ShouldBe(2);
        _mtp.Runs[0].Tests.ShouldBeNull();
        _mtp.Runs[1].Tests.ShouldNotBeNull().ShouldHaveSingleItem().Id.ShouldBe("a1");
        _vstest.Runs.ShouldHaveSingleItem().Tests.ShouldBeNull();
        session.ResultOf("b1")!.Outcome.ShouldBe(TestOutcome.NotRun);
    }

    [Fact(DisplayName = "Deve cancelar a execução e marcar como cancelado o teste que estava rodando")]
    [Trait("Category", "Success")]
    public async Task Cancel_DuringRun_ShouldThrowAndMarkRunningAsCancelled()
    {
        // Arrange
        using var session = CreateSession();
        await session.LoadAsync(Solution, [], TestContext.Current.CancellationToken);
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _mtp.Run = async (_, _, onResult, token) =>
        {
            onResult(new TestCaseResult("a1", TestOutcome.Running));
            running.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            return Result.Success();
        };

        // Act
        var run = session.RunAsync(["a1"], TestContext.Current.CancellationToken);
        await running.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromMilliseconds(100));
        session.Cancel();

        // Assert
        await Should.ThrowAsync<OperationCanceledException>(() => run);
        session.ResultOf("a1")!.Outcome.ShouldBe(TestOutcome.Cancelled);
        session.IsBusy.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve recusar uma operação nova enquanto outra está em andamento")]
    [Trait("Category", "Failed")]
    public async Task RunAsync_WhileBusy_ShouldReturnConflict()
    {
        // Arrange
        using var session = CreateSession();
        await session.LoadAsync(Solution, [], TestContext.Current.CancellationToken);
        var release = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _mtp.Run = (_, _, _, _) =>
        {
            started.TrySetResult();
            return release.Task;
        };
        var first = session.RunAsync(["a1"], TestContext.Current.CancellationToken);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        // Act
        var second = await session.RunAllAsync(TestContext.Current.CancellationToken);
        release.SetResult(Result.Success());

        // Assert
        second.IsFailure.ShouldBeTrue();
        second.Error.Code.ShouldBe(TestSession.BusyCode);
        (await first).IsSuccess.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve devolver falha com o projeto que não executou, sem perder os resultados dos outros")]
    [Trait("Category", "Failed")]
    public async Task RunAllAsync_OneProjectFails_ShouldReportItAndKeepOthers()
    {
        // Arrange
        using var session = CreateSession();
        await session.LoadAsync(Solution, [], TestContext.Current.CancellationToken);
        _mtp.Run = (_, _, onResult, _) =>
        {
            onResult(new TestCaseResult("a1", TestOutcome.Passed));
            return Task.FromResult(Result.Success());
        };
        _vstest.Run = (_, _, _, _) => Task.FromResult<Result>(Error.Unavailable("test host caiu"));

        // Act
        var run = await session.RunAllAsync(TestContext.Current.CancellationToken);

        // Assert
        run.IsFailure.ShouldBeTrue();
        run.Error.Message.ShouldBe("B.Tests: test host caiu");
        session.ResultOf("a1")!.Outcome.ShouldBe(TestOutcome.Passed);
    }
}