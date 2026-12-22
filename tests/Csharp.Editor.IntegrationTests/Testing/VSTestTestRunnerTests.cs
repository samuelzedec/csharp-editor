using System.Collections.Concurrent;
using System.Diagnostics;

using Csharp.Editor.Core.Testing;
using Csharp.Editor.Testing.VSTest;

namespace Csharp.Editor.IntegrationTests.Testing;

/// <summary>Modo de design do <c>vstest.console</c> contra os projetos VSTest da <c>TestSolution</c> (ver <c>EXPECTED.md</c>).</summary>
[Collection(TestRunnerCollection.Name)]
public sealed class VSTestTestRunnerTests(TestSolutionFixture fixture)
{
    public static TheoryData<string, string> Projects => new()
    {
        { "XunitV2.Tests", "Calc.XunitV2Tests" },
        { "NUnit.Tests", "Calc.NUnitTests" },
        { "MSTest.Tests", "Calc.MSTestTests" },
    };

    public static TheoryData<string> ProjectNames => ["XunitV2.Tests", "NUnit.Tests", "MSTest.Tests"];

    [Theory(DisplayName = "Deve descobrir os 7 testes com arquivo, linha e os casos parametrizados separados")]
    [Trait("Category", "Success")]
    [MemberData(nameof(Projects))]
    public async Task DiscoverAsync_VSTestProject_ShouldListTestsWithLocation(string projectName, string expectedNamespace)
    {
        // Arrange
        var project = fixture.Project(projectName);

        // Act
        var discovered = await new VSTestTestRunner().DiscoverAsync(project, TestContext.Current.CancellationToken);

        // Assert
        discovered.IsSuccess.ShouldBeTrue(discovered.IsFailure ? discovered.Error.Message : null);
        var tests = discovered.Value.ShouldNotBeNull();
        tests.Count.ShouldBe(7);
        tests.ShouldAllBe(test => test.Namespace == expectedNamespace && test.ClassName == "CalculadoraTests" && test.Location != null);
        var cases = tests.Where(test => test.MethodName == "Somar_Casos_Passa").ToList();
        cases.Count.ShouldBe(2);
        cases.ShouldAllBe(test => test.CaseName != null && test.FullyQualifiedName == $"{expectedNamespace}.CalculadoraTests.Somar_Casos_Passa");
        var simple = tests.Single(test => test.MethodName == "Somar_DoisNumeros_Passa");
        (simple.DisplayName, simple.CaseName, Path.GetFileName(simple.Location!.FilePath)).ShouldBe(("Somar_DoisNumeros_Passa", null, "CalculadoraTests.cs"));
    }

    [Theory(DisplayName = "Deve executar tudo com passou, falhou e ignorado, duração, mensagem, stack trace e saída")]
    [Trait("Category", "Success")]
    [MemberData(nameof(ProjectNames))]
    public async Task RunAsync_All_ShouldReportEachOutcome(string projectName)
    {
        // Arrange
        var project = fixture.Project(projectName);
        var runner = new VSTestTestRunner();
        var tests = (await runner.DiscoverAsync(project, TestContext.Current.CancellationToken)).Value.ShouldNotBeNull();
        ConcurrentDictionary<string, TestCaseResult> results = [];

        // Act
        var run = await runner.RunAsync(project, null, result => results[result.TestId] = result, TestContext.Current.CancellationToken);

        // Assert
        run.IsSuccess.ShouldBeTrue(run.IsFailure ? run.Error.Message : null);
        TestCaseResult Of(string method) => results[tests.First(test => test.MethodName == method).Id];
        results.Values.Count(result => result.Outcome == TestOutcome.Passed).ShouldBe(5);
        Of("Multiplicar_DoisNumeros_Falha").Outcome.ShouldBe(TestOutcome.Failed);
        Of("Multiplicar_DoisNumeros_Falha").ErrorMessage.ShouldNotBeNull().ShouldContain("5");
        Of("Multiplicar_DoisNumeros_Falha").StackTrace.ShouldNotBeNullOrEmpty();
        Of("Ignorado").Outcome.ShouldBe(TestOutcome.Skipped);
        Of("Saida_EscreveTexto_Passa").Output.ShouldNotBeNull().ShouldContain("saída do teste");
        Of("Lento_DezSegundos_Passa").Duration.ShouldNotBeNull().ShouldBeGreaterThan(TimeSpan.FromSeconds(9));
    }

    [Theory(DisplayName = "Deve executar só o teste pedido, mesmo com um runner que não fez a descoberta")]
    [Trait("Category", "Success")]
    [MemberData(nameof(ProjectNames))]
    public async Task RunAsync_Single_ShouldRunOnlyThatTest(string projectName)
    {
        // Arrange
        var project = fixture.Project(projectName);
        var tests = (await new VSTestTestRunner().DiscoverAsync(project, TestContext.Current.CancellationToken)).Value.ShouldNotBeNull();
        var target = tests.Single(test => test.MethodName == "Somar_DoisNumeros_Passa");
        ConcurrentBag<TestCaseResult> results = [];

        // Act
        var run = await new VSTestTestRunner().RunAsync(project, [target], results.Add, TestContext.Current.CancellationToken);

        // Assert
        run.IsSuccess.ShouldBeTrue(run.IsFailure ? run.Error.Message : null);
        var finished = results.Where(result => result.Outcome != TestOutcome.Running).ShouldHaveSingleItem();
        (finished.TestId, finished.Outcome).ShouldBe((target.Id, TestOutcome.Passed));
    }

    [Theory(DisplayName = "Deve interromper a execução ao cancelar, sem esperar o teste lento")]
    [Trait("Category", "Success")]
    [MemberData(nameof(ProjectNames))]
    public async Task RunAsync_Cancelled_ShouldStopQuickly(string projectName)
    {
        // Arrange
        var project = fixture.Project(projectName);
        var runner = new VSTestTestRunner();
        var tests = (await runner.DiscoverAsync(project, TestContext.Current.CancellationToken)).Value.ShouldNotBeNull();
        var slow = tests.Single(test => test.MethodName == "Lento_DezSegundos_Passa");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Act
        var run = runner.RunAsync(project, [slow], result =>
        {
            if (result.Outcome == TestOutcome.Running)
                running.TrySetResult();
        }, cancellation.Token);
        await running.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        var stopwatch = Stopwatch.StartNew();
        await cancellation.CancelAsync();

        // Assert
        await Should.ThrowAsync<OperationCanceledException>(() => run);
        stopwatch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(5));
    }
}