using System.Collections.Concurrent;
using System.Threading.Channels;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Testing;
using Csharp.Editor.Debugging.Adapter;
using Csharp.Editor.Debugging.Debugging;
using Csharp.Editor.Protocol.Dotnet;
using Csharp.Editor.Terminal.Sessions;
using Csharp.Editor.Testing;
using Csharp.Editor.Testing.Mtp;
using Csharp.Editor.Testing.VSTest;

namespace Csharp.Editor.IntegrationTests.Testing;

/// <summary>
/// Depurar teste (Fase 1E, E3) com o SharpDbg real: o debugger inicia o processo de teste do MTP no PTY e o
/// teste para no breakpoint do código testado. O VSTest só aceita anexar, o que o SharpDbg não faz.
/// </summary>
[Collection(TestRunnerCollection.Name)]
public sealed class DebugTestsTests(TestSolutionFixture fixture)
{
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(90);

    /// <summary>Sobe o SharpDbg, inicia o processo pedido no PTY sob ele, com os breakpoints, e devolve o pid.</summary>
    private sealed class DebuggerHost(string breakpointFile, int breakpointLine) : ITestHostLauncher, IAsyncDisposable
    {
        private readonly List<ITerminalSession> _terminals = [];

        public DebugSession? Session { get; private set; }

        public Channel<DebugStop> Stops { get; } = Channel.CreateUnbounded<DebugStop>();

        public async Task<Result<int>> StartAsync(TestHostStart start, CancellationToken cancellationToken)
        {
            var processId = 0;
            async Task<Result<int>> OpenAsync(ProgramTerminalRequest request, CancellationToken token)
            {
                var opened = await new PtyTerminalLauncher().StartAsync(
                    new TerminalStartOptions
                    {
                        WorkingDirectory = request.WorkingDirectory,
                        Columns = 160,
                        Rows = 40,
                        Shell = request.Arguments[0],
                        Arguments = [.. request.Arguments.Skip(1)],
                        Environment = request.Environment,
                    },
                    token);
                if (opened.IsFailure)
                    return opened.Error;

                lock (_terminals)
                    _terminals.Add(opened.Value);

                return processId = opened.Value.ProcessId;
            }

            var session = await DebugSession.StartAsync(new SharpDbgLauncher(), logger: null, cancellationToken, OpenAsync);
            if (session.IsFailure)
                return session.Error;

            Session = session.Value;
            Session.Stopped += stop => Stops.Writer.TryWrite(stop);
            var program = start.Arguments.FirstOrDefault(argument => argument.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) ?? start.FileName;
            var launch = new DebugLaunch(program, [], start.WorkingDirectory, start.Environment, [start.FileName, .. start.Arguments]);
            var launched = await Session.LaunchAsync(launch, new Dictionary<string, IReadOnlyList<BreakpointRequest>> { [breakpointFile] = [new(breakpointLine)] }, cancellationToken);
            return launched.IsFailure ? launched.Error : processId;
        }

        public async ValueTask DisposeAsync()
        {
            if (Session is { } session)
                await session.DisposeAsync();

            foreach (var terminal in _terminals)
                await terminal.DisposeAsync();
        }
    }

    [Fact(DisplayName = "Deve depurar um teste MTP pelo debugger e parar no breakpoint do código testado")]
    [Trait("Category", "Success")]
    public async Task RunAsync_MtpWithDebugger_ShouldStopAtBreakpointAndFinish()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var project = fixture.Project("XunitV3.Tests");
        var runner = new MtpTestRunner();
        var discovered = await runner.DiscoverAsync(project, cancellationToken);
        var test = discovered.Value.ShouldNotBeNull().Single(test => test.MethodName == "Somar_DoisNumeros_Passa");
        var source = RealPath.Of(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(project.ProjectPath)!, "..", "..", "src", "Calc", "Calculadora.cs")));
        var line = File.ReadAllLines(source).ToList().FindIndex(text => text.Contains("Somar(int a, int b)", StringComparison.Ordinal)) + 1;
        await using var host = new DebuggerHost(source, line);
        ConcurrentDictionary<string, TestCaseResult> results = [];

        // Act
        var run = runner.RunAsync(project, [test], result => results[result.TestId] = result, cancellationToken, host);
        DebugStop stop;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeout.CancelAfter(StopTimeout);
            stop = await host.Stops.Reader.ReadAsync(timeout.Token);
        }

        var session = host.Session.ShouldNotBeNull();
        var frames = await session.StackTraceAsync(stop.ThreadId ?? 0, cancellationToken);
        await session.ContinueAsync(stop.ThreadId ?? 0, cancellationToken);
        var finished = await run.WaitAsync(StopTimeout, cancellationToken);

        // Assert
        finished.IsSuccess.ShouldBeTrue(finished.IsFailure ? finished.Error.Message : null);
        stop.Reason.ShouldBe(DebugStopReason.Breakpoint);
        var top = frames.Value.ShouldNotBeNull().First();
        (Path.GetFileName(top.Path), top.Line).ShouldBe(("Calculadora.cs", line));
        results[test.Id].Outcome.ShouldBe(TestOutcome.Passed);
    }

    [Fact(DisplayName = "Deve recusar depurar teste VSTest, que só aceita anexar ao test host")]
    [Trait("Category", "Failed")]
    public async Task RunAsync_VSTestWithDebugger_ShouldFailUnsupported()
    {
        // Arrange
        var project = fixture.Project("XunitV2.Tests");
        await using var host = new DebuggerHost("/sem/arquivo.cs", 1);

        // Act
        var run = await new VSTestTestRunner().RunAsync(project, null, _ => { }, TestContext.Current.CancellationToken, host);

        // Assert
        run.IsFailure.ShouldBeTrue();
        run.Error.Code.ShouldBe(TestingCodes.DebugUnsupported);
        host.Session.ShouldBeNull();
    }
}