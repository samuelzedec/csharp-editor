using System.Collections.Concurrent;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Testing;
using Csharp.Editor.Protocol.Dotnet;
using Csharp.Editor.Testing.VSTest;

using Microsoft.Extensions.Logging;

using static Csharp.Editor.UnitTests.Testing.FakeVSTestConsole;

namespace Csharp.Editor.UnitTests.Testing;

public sealed class VSTestTestRunnerTests
{
    private static readonly TestProject Project = new("/s/Calc.Tests.csproj", "Calc.Tests", "/s/bin/Calc.Tests.dll", TestPlatform.VSTest);
    private static readonly string Found = Message("TestDiscovery.TestFound", $"[{TestCase("a", "N.C.Primeiro", "Primeiro")},{TestCase("b", "N.C.Segundo", "Segundo")}]");
    private static readonly string DiscoveryCompleted = Message("TestDiscovery.Completed", """{"TotalTests":2,"LastDiscoveredTests":null,"IsAborted":false}""");

    /// <summary>Cada sessão aberta pelo runner é atendida pelo próximo roteiro de console falso.</summary>
    private sealed class Consoles(params Func<FakeVSTestConsole, Task>[] scripts)
    {
        private int _next;

        public List<string> ConsolePaths { get; } = [];
        public List<Task> Running { get; } = [];

        public async Task<Result<VSTestSession>> StartAsync(string consolePath, string workingDirectory, ILogger logger, CancellationToken cancellationToken)
        {
            ConsolePaths.Add(consolePath);
            var (client, server) = DuplexStream.CreatePair();
            var console = new FakeVSTestConsole(server);
            var script = scripts[_next++];
            Running.Add(Task.Run(async () =>
            {
                await console.HandshakeAsync();
                await script(console);
            }, cancellationToken));

            var session = new VSTestSession(client, logger);
            var handshake = await session.HandshakeAsync(cancellationToken);
            return handshake.IsSuccess ? session : handshake.Error;
        }
    }

    private static VSTestTestRunner CreateRunner(Consoles consoles) =>
        new(new FakeDotnetCli(_ => new DotnetCommandResult(0, ["/sdk/vstest.console.dll"])), consoles.StartAsync);

    private static async Task DiscoverScriptAsync(FakeVSTestConsole console)
    {
        (await console.ReceiveAsync())["MessageType"]!.GetValue<string>().ShouldBe("TestDiscovery.Start");
        await console.SendAsync(Found);
        await console.SendAsync(DiscoveryCompleted);
    }

    [Fact(DisplayName = "Deve executar o subconjunto mandando os TestCase da descoberta e avisar quem está rodando uma vez só")]
    [Trait("Category", "Success")]
    public async Task RunAsync_Subset_ShouldSendDiscoveredTestCases()
    {
        // Arrange
        string? sentIds = null;
        var consoles = new Consoles(DiscoverScriptAsync, async console =>
        {
            var run = await console.ReceiveAsync();
            sentIds = string.Join(',', run["Payload"]!["TestCases"]!.AsArray().Select(testCase => testCase!["Id"]!.GetValue<string>()));
            run["Payload"]!["Sources"].ShouldBeNull();
            var active = Message("TestExecution.StatsChange", $$"""{"NewTestResults":[],"ActiveTests":[{{TestCase("b", "N.C.Segundo", "Segundo")}}]}""");
            await console.SendAsync(active);
            await console.SendAsync(active);
            await console.SendAsync(Message("TestExecution.StatsChange", """{"NewTestResults":[{"TestCase":{"Id":"b"},"Outcome":1,"Duration":"00:00:00.5000000"}],"ActiveTests":[]}"""));
            await console.SendAsync(Message("TestExecution.Completed", """{"TestRunCompleteArgs":{"IsAborted":false,"Error":null},"LastRunTests":null}"""));
        });
        var runner = CreateRunner(consoles);
        var tests = (await runner.DiscoverAsync(Project, TestContext.Current.CancellationToken)).Value.ShouldNotBeNull();
        ConcurrentQueue<TestCaseResult> results = [];

        // Act
        var run = await runner.RunAsync(Project, [tests[1]], results.Enqueue, TestContext.Current.CancellationToken);

        // Assert
        run.IsSuccess.ShouldBeTrue();
        await Task.WhenAll(consoles.Running);
        sentIds.ShouldBe("b");
        results.ShouldBe([new TestCaseResult("b", TestOutcome.Running), new TestCaseResult("b", TestOutcome.Passed, TimeSpan.FromMilliseconds(500))]);
        consoles.ConsolePaths.ShouldBe(["/sdk/vstest.console.dll", "/sdk/vstest.console.dll"]);
    }

    [Fact(DisplayName = "Deve descobrir de novo na mesma sessão quando o teste pedido veio de outra descoberta")]
    [Trait("Category", "Success")]
    public async Task RunAsync_UnknownTests_ShouldRediscoverFirst()
    {
        // Arrange
        string? sentIds = null;
        var consoles = new Consoles(async console =>
        {
            await DiscoverScriptAsync(console);
            var run = await console.ReceiveAsync();
            sentIds = string.Join(',', run["Payload"]!["TestCases"]!.AsArray().Select(testCase => testCase!["Id"]!.GetValue<string>()));
            await console.SendAsync(Message("TestExecution.Completed", """{"TestRunCompleteArgs":{"Error":null}}"""));
        });
        var test = new DiscoveredTest("a", Project.ProjectPath, "N.C.Primeiro", "Primeiro", "N", "C", "Primeiro", null, null, []);

        // Act
        var run = await CreateRunner(consoles).RunAsync(Project, [test], _ => { }, TestContext.Current.CancellationToken);

        // Assert
        run.IsSuccess.ShouldBeTrue();
        await Task.WhenAll(consoles.Running);
        sentIds.ShouldBe("a");
    }

    [Fact(DisplayName = "Deve pedir Abort ao cancelar e encerrar com cancelamento quando o vstest confirmar")]
    [Trait("Category", "Success")]
    public async Task RunAsync_Cancelled_ShouldSendAbort()
    {
        // Arrange
        string? afterCancel = null;
        var consoles = new Consoles(async console =>
        {
            (await console.ReceiveAsync())["Payload"]!["Sources"]!.AsArray().Single()!.GetValue<string>().ShouldBe(Project.TargetPath);
            await console.SendAsync(Message("TestExecution.StatsChange", $$"""{"ActiveTests":[{{TestCase("a", "N.C.Primeiro", "Primeiro")}}]}"""));
            afterCancel = (await console.ReceiveAsync())["MessageType"]!.GetValue<string>();
            await console.SendAsync(Message("TestExecution.Completed", """{"TestRunCompleteArgs":{"IsAborted":true,"Error":null}}"""));
        });
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // Act
        var run = CreateRunner(consoles).RunAsync(Project, null, result =>
        {
            if (result.Outcome == TestOutcome.Running)
                cancellation.Cancel();
        }, cancellation.Token);

        // Assert
        await Should.ThrowAsync<OperationCanceledException>(() => run);
        await Task.WhenAll(consoles.Running);
        afterCancel.ShouldBe("TestExecution.Abort");
    }

    [Fact(DisplayName = "Deve devolver falha quando o vstest termina a execução com erro")]
    [Trait("Category", "Failed")]
    public async Task RunAsync_CompletedWithError_ShouldFail()
    {
        // Arrange
        var consoles = new Consoles(async console =>
        {
            await console.ReceiveAsync();
            await console.SendAsync(Message("TestExecution.Completed", """{"TestRunCompleteArgs":{"Error":{"Message":"test host caiu"}}}"""));
        });

        // Act
        var run = await CreateRunner(consoles).RunAsync(Project, null, _ => { }, TestContext.Current.CancellationToken);

        // Assert
        run.IsFailure.ShouldBeTrue();
        run.Error.Message.ShouldContain("test host caiu");
    }
}