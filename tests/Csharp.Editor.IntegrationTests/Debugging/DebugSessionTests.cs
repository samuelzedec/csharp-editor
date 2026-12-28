using System.Threading.Channels;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Running;
using Csharp.Editor.Debugging.Adapter;
using Csharp.Editor.Debugging.Debugging;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Protocol.Dotnet;
using Csharp.Editor.Terminal.Sessions;

namespace Csharp.Editor.IntegrationTests.Debugging;

/// <summary>Depurar o <c>Hello.Console</c> da <c>RunSolution</c> com o SharpDbg real, pelo DAP (Fase 1E, E3).</summary>
public sealed class DebugSessionTests
{
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(60);

    private sealed class Debuggee : IAsyncDisposable
    {
        private readonly Channel<DebugStop> _stops = Channel.CreateUnbounded<DebugStop>();
        private readonly List<DebugOutput> _output = [];

        private Debuggee(SampleWorkspace workspace, DebugSession session)
        {
            Workspace = workspace;
            Session = session;
            session.Stopped += stop => _stops.Writer.TryWrite(stop);
            session.Output += output =>
            {
                lock (_output)
                    _output.Add(output);
            };
        }

        public SampleWorkspace Workspace { get; }

        public DebugSession Session { get; }

        public string Counter => RealPath.Of(Workspace.PathOf("src/Hello.Console/Counter.cs"));

        public string Program => RealPath.Of(Workspace.PathOf("src/Hello.Console/Program.cs"));

        public string Output
        {
            get
            {
                lock (_output)
                    return string.Concat(_output.Where(output => output.Category == "stdout").Select(output => output.Text));
            }
        }

        public static async Task<Debuggee> StartAsync(CancellationToken cancellationToken, Func<ProgramTerminalRequest, CancellationToken, Task<Result<int>>>? runInTerminal = null)
        {
            var workspace = SampleWorkspace.Copy("RunSolution");
            var project = RealPath.Of(workspace.PathOf("src/Hello.Console/Hello.Console.csproj"));
            var build = await new SolutionBuilder().BuildAsync(project, null, cancellationToken);
            build.IsSuccess.ShouldBeTrue(build.IsFailure ? build.Error.Message : null);

            var session = await DebugSession.StartAsync(new SharpDbgLauncher(), logger: null, cancellationToken, runInTerminal);
            session.IsSuccess.ShouldBeTrue(session.IsFailure ? session.Error.Message : null);
            return new Debuggee(workspace, session.Value);
        }

        public async Task<DebugLaunch> LaunchFor(string arguments, CancellationToken cancellationToken)
        {
            var project = new RunnableProject("Hello.Console", RealPath.Of(Workspace.PathOf("src/Hello.Console/Hello.Console.csproj")), ["net11.0"], false, []);
            var profile = new LaunchProfile("debug", arguments, new Dictionary<string, string>(), null);
            var launch = await new DebugLaunchResolver(new DotnetCli()).ResolveAsync(new RunConfiguration(project, "net11.0", profile), cancellationToken);
            launch.IsSuccess.ShouldBeTrue(launch.IsFailure ? launch.Error.Message : null);
            return launch.Value;
        }

        public async Task<DebugStop> NextStopAsync(CancellationToken cancellationToken) =>
            await _stops.Reader.ReadAsync(cancellationToken).AsTask().WaitAsync(StopTimeout, cancellationToken);

        public async Task<DebugFrame> TopFrameAsync(DebugStop stop, CancellationToken cancellationToken)
        {
            var frames = await Session.StackTraceAsync(stop.ThreadId ?? 0, cancellationToken);
            frames.IsSuccess.ShouldBeTrue(frames.IsFailure ? frames.Error.Message : null);
            return frames.Value.First(frame => frame.Path is not null);
        }

        public async Task<IReadOnlyList<DebugVariable>> LocalsAsync(DebugFrame frame, CancellationToken cancellationToken)
        {
            var scopes = await Session.ScopesAsync(frame.Id, cancellationToken);
            scopes.IsSuccess.ShouldBeTrue(scopes.IsFailure ? scopes.Error.Message : null);
            var variables = await Session.VariablesAsync(scopes.Value[0].VariablesReference, cancellationToken);
            variables.IsSuccess.ShouldBeTrue(variables.IsFailure ? variables.Error.Message : null);
            return variables.Value;
        }

        public async ValueTask DisposeAsync()
        {
            await Session.DisposeAsync();
            Workspace.Dispose();
        }
    }

    private static int LineOf(string path, string text) =>
        Array.FindIndex(File.ReadAllLines(path), line => line.Contains(text, StringComparison.Ordinal)) + 1;

    [Fact(DisplayName = "Deve parar no breakpoint dentro do método async e mostrar pilha e variáveis")]
    [Trait("Category", "Success")]
    public async Task Launch_BreakpointInAsyncMethod_ShouldStopWithStackAndLocals()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var debuggee = await Debuggee.StartAsync(cancellationToken);
        var line = LineOf(debuggee.Counter, "total += value;");
        var launch = await debuggee.LaunchFor("--sum", cancellationToken);

        // Act
        var launched = await debuggee.Session.LaunchAsync(launch, new Dictionary<string, IReadOnlyList<BreakpointRequest>> { [debuggee.Counter] = [new(line)] }, cancellationToken);
        var stop = await debuggee.NextStopAsync(cancellationToken);

        // Assert
        launched.IsSuccess.ShouldBeTrue(launched.IsFailure ? launched.Error.Message : null);
        stop.Reason.ShouldBe(DebugStopReason.Breakpoint);
        var frame = await debuggee.TopFrameAsync(stop, cancellationToken);
        frame.Path.ShouldBe(debuggee.Counter);
        frame.Line.ShouldBe(line);
        frame.Name.ShouldContain("SumAsync");
        var locals = await debuggee.LocalsAsync(frame, cancellationToken);
        locals.ShouldContain(variable => variable.Name == "value" && variable.Value == "1");
        locals.ShouldContain(variable => variable.Name == "total" && variable.Value == "0");
        var evaluated = await debuggee.Session.EvaluateAsync("value * 10", frame.Id, cancellationToken);
        evaluated.IsSuccess.ShouldBeTrue(evaluated.IsFailure ? evaluated.Error.Message : null);
        evaluated.Value.Result.ShouldBe("10");
    }

    [Fact(DisplayName = "Deve dar step over num await e parar na linha seguinte do mesmo método")]
    [Trait("Category", "Success")]
    public async Task StepOver_Await_ShouldStopOnNextLine()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var debuggee = await Debuggee.StartAsync(cancellationToken);
        var awaitLine = LineOf(debuggee.Counter, "await Task.Delay(1);");
        var launch = await debuggee.LaunchFor("--sum", cancellationToken);
        await debuggee.Session.LaunchAsync(launch, new Dictionary<string, IReadOnlyList<BreakpointRequest>> { [debuggee.Counter] = [new(awaitLine)] }, cancellationToken);
        var first = await debuggee.NextStopAsync(cancellationToken);
        await debuggee.Session.SetBreakpointsAsync(debuggee.Counter, [], cancellationToken);

        // Act
        var stepped = await debuggee.Session.StepOverAsync(first.ThreadId ?? 0, cancellationToken);
        var stop = await debuggee.NextStopAsync(cancellationToken);

        // Assert
        stepped.IsSuccess.ShouldBeTrue(stepped.IsFailure ? stepped.Error.Message : null);
        stop.Reason.ShouldBe(DebugStopReason.Step);
        var frame = await debuggee.TopFrameAsync(stop, cancellationToken);
        frame.Path.ShouldBe(debuggee.Counter);
        frame.Line.ShouldBe(awaitLine + 1);
    }

    [Fact(DisplayName = "Deve parar no breakpoint condicional só quando a condição vale")]
    [Trait("Category", "Success")]
    public async Task Launch_ConditionalBreakpoint_ShouldStopOnlyWhenTrue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var debuggee = await Debuggee.StartAsync(cancellationToken);
        var line = LineOf(debuggee.Counter, "total += value;");
        var launch = await debuggee.LaunchFor("--sum", cancellationToken);

        // Act
        await debuggee.Session.LaunchAsync(launch, new Dictionary<string, IReadOnlyList<BreakpointRequest>> { [debuggee.Counter] = [new(line, "value == 2")] }, cancellationToken);
        var stop = await debuggee.NextStopAsync(cancellationToken);

        // Assert
        var locals = await debuggee.LocalsAsync(await debuggee.TopFrameAsync(stop, cancellationToken), cancellationToken);
        locals.ShouldContain(variable => variable.Name == "value" && variable.Value == "2");
        locals.ShouldContain(variable => variable.Name == "total" && variable.Value == "1");
    }

    [Fact(DisplayName = "Deve continuar até o fim e terminar com a saída do programa e código 0")]
    [Trait("Category", "Success")]
    public async Task Continue_ToEnd_ShouldEndWithOutputAndExitCode()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var debuggee = await Debuggee.StartAsync(cancellationToken);
        var line = LineOf(debuggee.Counter, "total += value;");
        var launch = await debuggee.LaunchFor("--sum", cancellationToken);
        await debuggee.Session.LaunchAsync(launch, new Dictionary<string, IReadOnlyList<BreakpointRequest>> { [debuggee.Counter] = [new(line)] }, cancellationToken);
        var stop = await debuggee.NextStopAsync(cancellationToken);
        await debuggee.Session.SetBreakpointsAsync(debuggee.Counter, [], cancellationToken);

        // Act
        await debuggee.Session.ContinueAsync(stop.ThreadId ?? 0, cancellationToken);
        var exitCode = await debuggee.Session.Completion.WaitAsync(StopTimeout, cancellationToken);

        // Assert
        exitCode.ShouldBe(0);
        debuggee.Output.ShouldContain("Soma: 6");
    }

    [Fact(DisplayName = "Deve parar na exceção não tratada mostrando tipo, mensagem e onde foi lançada")]
    [Trait("Category", "Failed")]
    public async Task Launch_UnhandledException_ShouldStopWithExceptionInfo()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var debuggee = await Debuggee.StartAsync(cancellationToken);
        var launch = await debuggee.LaunchFor("--crash", cancellationToken);

        // Act
        await debuggee.Session.LaunchAsync(launch, new Dictionary<string, IReadOnlyList<BreakpointRequest>>(), cancellationToken);
        var stop = await debuggee.NextStopAsync(cancellationToken);

        // Assert
        stop.Reason.ShouldBe(DebugStopReason.Exception);
        var exception = await debuggee.Session.ExceptionInfoAsync(stop.ThreadId ?? 0, cancellationToken);
        exception.IsSuccess.ShouldBeTrue(exception.IsFailure ? exception.Error.Message : null);
        exception.Value.ShouldNotBeNull();
        exception.Value.TypeName.ShouldNotBeNull().ShouldContain("InvalidOperationException");
        exception.Value.Message.ShouldNotBeNull().ShouldContain("Falha de propósito");
        exception.Value.ThrowSite.ShouldBe(new SourceLocation(debuggee.Program, LineOf(debuggee.Program, "throw new InvalidOperationException")));
    }

    [Fact(DisplayName = "Deve rodar o programa depurado no terminal da IDE, com entrada, saída e breakpoint")]
    [Trait("Category", "Success")]
    public async Task Launch_RunInTerminal_ShouldUsePtyForInputAndOutput()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        ITerminalSession? terminal = null;
        async Task<Result<int>> OpenAsync(ProgramTerminalRequest request, CancellationToken token)
        {
            var started = await new PtyTerminalLauncher().StartAsync(
                new TerminalStartOptions
                {
                    WorkingDirectory = request.WorkingDirectory,
                    Columns = 120,
                    Rows = 30,
                    Shell = request.Arguments[0],
                    Arguments = [.. request.Arguments.Skip(1)],
                    Environment = request.Environment,
                },
                token);
            if (started.IsFailure)
                return started.Error;

            terminal = started.Value;
            return terminal.ProcessId;
        }

        await using var debuggee = await Debuggee.StartAsync(cancellationToken, OpenAsync);
        var line = LineOf(debuggee.Counter, "total += value;");
        var launch = await debuggee.LaunchFor("--ask --sum", cancellationToken);

        // Act
        var launched = await debuggee.Session.LaunchAsync(launch, new Dictionary<string, IReadOnlyList<BreakpointRequest>> { [debuggee.Counter] = [new(line)] }, cancellationToken);
        await WaitForScreenAsync(() => terminal, screen => screen.Contains("Seu nome:", StringComparison.Ordinal), cancellationToken);
        terminal!.Write("Rider\r"u8);
        var stop = await debuggee.NextStopAsync(cancellationToken);
        await debuggee.Session.SetBreakpointsAsync(debuggee.Counter, [], cancellationToken);
        await debuggee.Session.ContinueAsync(stop.ThreadId ?? 0, cancellationToken);
        var screen = await WaitForScreenAsync(() => terminal, text => text.Contains("Soma: 6", StringComparison.Ordinal), cancellationToken);

        // Assert
        launched.IsSuccess.ShouldBeTrue(launched.IsFailure ? launched.Error.Message : null);
        stop.Reason.ShouldBe(DebugStopReason.Breakpoint);
        screen.ShouldContain("Olá, Rider!");
        await terminal.DisposeAsync();
    }

    private static async Task<string> WaitForScreenAsync(Func<ITerminalSession?> session, Func<string, bool> condition, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(StopTimeout);
        while (true)
        {
            if (session() is { } current)
            {
                string screen;
                lock (current.SyncRoot)
                    screen = current.Emulator.GetScreenText();

                if (condition(screen))
                    return screen;
            }

            await Task.Delay(100, timeout.Token);
        }
    }
}