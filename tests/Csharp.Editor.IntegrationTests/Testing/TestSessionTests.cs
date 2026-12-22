using System.Collections.Concurrent;
using System.Diagnostics;

using Csharp.Editor.Core.Testing;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Testing.Session;

namespace Csharp.Editor.IntegrationTests.Testing;

/// <summary>A sessão inteira (build, descoberta e execução com MTP e VSTest) contra as soluções de <c>samples/</c>.</summary>
[Collection(TestRunnerCollection.Name)]
public sealed class TestSessionTests
{
    private static IEnumerable<DiscoveredTest> AllTests(TestSession session) => session.Trees.SelectMany(tree => tree.Tests());

    [Fact(DisplayName = "Deve carregar a TestSolution, executar tudo com os totais do EXPECTED.md e reexecutar só os que falharam")]
    [Trait("Category", "Success")]
    public async Task RunAllThenFailed_TestSolution_ShouldMatchExpected()
    {
        // Arrange
        using var workspace = SampleWorkspace.Copy("TestSolution");
        using var session = new TestSession();
        var batches = 0;
        session.ResultsReceived += _ => Interlocked.Increment(ref batches);
        var load = await session.LoadAsync(workspace.PathOf("TestSolution.slnx"), [], TestContext.Current.CancellationToken);
        load.IsSuccess.ShouldBeTrue(load.IsFailure ? load.Error.Message : null);

        // Act
        var runAll = await session.RunAllAsync(TestContext.Current.CancellationToken);
        var outcomes = AllTests(session).Select(test => session.ResultOf(test.Id)?.Outcome).ToList();
        var runFailed = await session.RunFailedAsync(TestContext.Current.CancellationToken);

        // Assert
        session.Trees.Select(tree => tree.DisplayName).ShouldBe(["MSTest.Tests", "NUnit.Tests", "XunitV2.Tests", "XunitV3.Tests"]);
        session.DiscoveryErrors.ShouldBeEmpty();
        outcomes.Count.ShouldBe(28);
        runAll.IsSuccess.ShouldBeTrue(runAll.IsFailure ? runAll.Error.Message : null);
        (outcomes.Count(o => o == TestOutcome.Passed), outcomes.Count(o => o == TestOutcome.Failed), outcomes.Count(o => o == TestOutcome.Skipped)).ShouldBe((20, 4, 4));
        runFailed.IsSuccess.ShouldBeTrue(runFailed.IsFailure ? runFailed.Error.Message : null);
        AllTests(session).Where(test => session.ResultOf(test.Id)?.Outcome == TestOutcome.Failed).Select(test => test.MethodName).Distinct().ShouldBe(["Multiplicar_DoisNumeros_Falha"]);
        batches.ShouldBeGreaterThan(1);
    }

    [Fact(DisplayName = "Deve cancelar a execução dos testes lentos de todos os projetos sem esperar os 10 segundos")]
    [Trait("Category", "Success")]
    public async Task Cancel_SlowTestsInAllProjects_ShouldStopQuickly()
    {
        // Arrange
        using var workspace = SampleWorkspace.Copy("TestSolution");
        using var session = new TestSession();
        (await session.LoadAsync(workspace.PathOf("TestSolution.slnx"), [], TestContext.Current.CancellationToken)).IsSuccess.ShouldBeTrue();
        var slow = AllTests(session).Where(test => test.MethodName == "Lento_DezSegundos_Passa").Select(test => test.Id).ToList();
        ConcurrentDictionary<string, bool> running = [];
        var allRunning = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.ResultsReceived += batch =>
        {
            foreach (var result in batch.Where(result => result.Outcome == TestOutcome.Running))
                running[result.TestId] = true;

            if (running.Count == slow.Count)
                allRunning.TrySetResult();
        };

        // Act
        var run = session.RunAsync(slow, TestContext.Current.CancellationToken);
        await allRunning.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        var stopwatch = Stopwatch.StartNew();
        session.Cancel();

        // Assert
        await Should.ThrowAsync<OperationCanceledException>(() => run);
        stopwatch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(5));
        slow.ShouldAllBe(id => session.ResultOf(id)!.Outcome == TestOutcome.Cancelled);
    }

    [Fact(DisplayName = "Deve descobrir e executar os testes da SampleSolution")]
    [Trait("Category", "Success")]
    public async Task RunAll_SampleSolution_ShouldPass()
    {
        // Arrange
        using var workspace = SampleWorkspace.Copy("SampleSolution");
        using var session = new TestSession();
        (await session.LoadAsync(workspace.PathOf("SampleSolution.slnx"), [], TestContext.Current.CancellationToken)).IsSuccess.ShouldBeTrue();

        // Act
        var run = await session.RunAllAsync(TestContext.Current.CancellationToken);

        // Assert
        run.IsSuccess.ShouldBeTrue(run.IsFailure ? run.Error.Message : null);
        var tests = AllTests(session).ToList();
        tests.Count.ShouldBe(2);
        tests.ShouldAllBe(test => session.ResultOf(test.Id)!.Outcome == TestOutcome.Passed);
    }
}