using System.Collections.Concurrent;
using System.Diagnostics;

using Csharp.Editor.Core.Testing;
using Csharp.Editor.Testing.Mtp;

namespace Csharp.Editor.IntegrationTests.Testing;

/// <summary>Modo servidor do MTP contra o <c>XunitV3.Tests</c> da <c>TestSolution</c> (ver <c>EXPECTED.md</c>).</summary>
[Collection(TestRunnerCollection.Name)]
public sealed class MtpTestRunnerTests(TestSolutionFixture fixture)
{
    private TestProject Project => fixture.Project("XunitV3.Tests");

    [Fact(DisplayName = "Deve descobrir os 7 testes do xUnit v3 com arquivo, linha e os casos da Theory separados")]
    [Trait("Category", "Success")]
    public async Task DiscoverAsync_XunitV3_ShouldListTestsWithLocation()
    {
        // Act
        var discovered = await new MtpTestRunner().DiscoverAsync(Project, TestContext.Current.CancellationToken);

        // Assert
        discovered.IsSuccess.ShouldBeTrue(discovered.IsFailure ? discovered.Error.Message : null);
        var tests = discovered.Value.ShouldNotBeNull();
        tests.Count.ShouldBe(7);
        tests.ShouldAllBe(test => test.Namespace == "Calc.XunitV3Tests" && test.ClassName == "CalculadoraTests" && test.Location != null);
        tests.Where(test => test.MethodName == "Somar_Casos_Passa").Select(test => test.CaseName).Order().ShouldBe(
            ["Somar_Casos_Passa(a: 1, b: 1, esperado: 2)", "Somar_Casos_Passa(a: 2, b: 2, esperado: 4)"]);
        var simple = tests.Single(test => test.MethodName == "Somar_DoisNumeros_Passa");
        (simple.DisplayName, simple.CaseName, Path.GetFileName(simple.Location!.FilePath)).ShouldBe(("Somar_DoisNumeros_Passa", null, "CalculadoraTests.cs"));
    }

    [Fact(DisplayName = "Deve executar tudo com passou, falhou e ignorado, duração, mensagem, stack trace e saída")]
    [Trait("Category", "Success")]
    public async Task RunAsync_All_ShouldReportEachOutcome()
    {
        // Arrange
        var runner = new MtpTestRunner();
        var tests = (await runner.DiscoverAsync(Project, TestContext.Current.CancellationToken)).Value.ShouldNotBeNull();
        ConcurrentDictionary<string, TestCaseResult> results = [];

        // Act
        var run = await runner.RunAsync(Project, null, result => results[result.TestId] = result, TestContext.Current.CancellationToken);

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

    [Fact(DisplayName = "Deve executar só o teste pedido")]
    [Trait("Category", "Success")]
    public async Task RunAsync_Single_ShouldRunOnlyThatTest()
    {
        // Arrange
        var runner = new MtpTestRunner();
        var tests = (await runner.DiscoverAsync(Project, TestContext.Current.CancellationToken)).Value.ShouldNotBeNull();
        var target = tests.Single(test => test.MethodName == "Somar_DoisNumeros_Passa");
        ConcurrentBag<TestCaseResult> results = [];

        // Act
        var run = await runner.RunAsync(Project, [target], results.Add, TestContext.Current.CancellationToken);

        // Assert
        run.IsSuccess.ShouldBeTrue();
        results.Where(result => result.Outcome != TestOutcome.Running).ShouldHaveSingleItem().TestId.ShouldBe(target.Id);
    }

    [Fact(DisplayName = "Deve interromper a execução ao cancelar, sem esperar o teste lento")]
    [Trait("Category", "Success")]
    public async Task RunAsync_Cancelled_ShouldStopQuickly()
    {
        // Arrange
        var runner = new MtpTestRunner();
        var tests = (await runner.DiscoverAsync(Project, TestContext.Current.CancellationToken)).Value.ShouldNotBeNull();
        var slow = tests.Single(test => test.MethodName == "Lento_DezSegundos_Passa");
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopwatch = Stopwatch.StartNew();

        // Act
        var run = runner.RunAsync(Project, [slow], result =>
        {
            if (result.Outcome == TestOutcome.Running)
                running.TrySetResult();
        }, cancellation.Token);
        await running.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();

        // Assert
        await Should.ThrowAsync<OperationCanceledException>(() => run);
        stopwatch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(9));
    }
}