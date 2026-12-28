using Csharp.Editor.Core.Common;
using Csharp.Editor.Debugging.Adapter;
using Csharp.Editor.Debugging.Debugging;
using Csharp.Editor.UnitTests.Debugging.Dap;

using NSubstitute;

namespace Csharp.Editor.UnitTests.Debugging.Debugging;

public sealed class DebugSessionTests
{
    private static readonly DebugLaunch Launch = new("/s/bin/App.dll", ["--sum"], "/s", new Dictionary<string, string> { ["A"] = "1" });

    private static readonly Dictionary<string, IReadOnlyList<BreakpointRequest>> NoBreakpoints = [];

    private static async Task<DebugSession> StartAsync(FakeDebugAdapter adapter)
    {
        var started = await DebugSession.StartAsync(adapter, logger: null, TestContext.Current.CancellationToken);
        started.IsSuccess.ShouldBeTrue(started.IsFailure ? started.Error.Message : null);
        return started.Value;
    }

    private static Dictionary<string, IReadOnlyList<BreakpointRequest>> Breakpoints(string path, params BreakpointRequest[] requests) =>
        new() { [path] = requests };

    [Theory(DisplayName = "Deve mandar breakpoints e configurationDone depois do initialized, chegue ele antes ou depois do launch")]
    [Trait("Category", "Success")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LaunchAsync_ShouldConfigureAfterInitialized(bool initializedAfterLaunch)
    {
        // Arrange
        await using var adapter = new FakeDebugAdapter { InitializedAfterLaunch = initializedAfterLaunch };
        await using var session = await StartAsync(adapter);

        // Act
        var result = await session.LaunchAsync(Launch, Breakpoints("/nao/existe/Counter.cs", new(9), new(12, "value == 2")), TestContext.Current.CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.IsFailure ? result.Error.Message : null);
        adapter.Commands.ShouldBe(["initialize", "launch", "setBreakpoints", "setExceptionBreakpoints", "configurationDone"]);
    }

    [Fact(DisplayName = "Deve lançar a dll com argumentos, pasta, ambiente e só o código do usuário")]
    [Trait("Category", "Success")]
    public async Task LaunchAsync_ShouldSendLaunchArguments()
    {
        // Arrange
        await using var adapter = new FakeDebugAdapter();
        await using var session = await StartAsync(adapter);

        // Act
        await session.LaunchAsync(Launch, NoBreakpoints, TestContext.Current.CancellationToken);

        // Assert
        var launch = adapter.Requests.Single(request => request.Command == "launch").Arguments!;
        ((string)launch["program"]!).ShouldBe("/s/bin/App.dll");
        launch["args"]!.AsArray().Select(node => (string)node!).ShouldBe(["--sum"]);
        ((string)launch["cwd"]!).ShouldBe("/s");
        ((string)launch["env"]!["A"]!).ShouldBe("1");
        ((bool)launch["justMyCode"]!).ShouldBeTrue();
        ((string)launch["console"]!).ShouldBe("internalConsole");
    }

    [Fact(DisplayName = "Deve mandar linha e condição dos breakpoints, sem condição vazia")]
    [Trait("Category", "Success")]
    public async Task LaunchAsync_ShouldSendBreakpointsWithConditions()
    {
        // Arrange
        await using var adapter = new FakeDebugAdapter();
        await using var session = await StartAsync(adapter);

        // Act
        await session.LaunchAsync(Launch, Breakpoints("/nao/existe/Counter.cs", new(9, " "), new(12, "value == 2")), TestContext.Current.CancellationToken);

        // Assert
        var arguments = adapter.Requests.Single(request => request.Command == "setBreakpoints").Arguments!;
        ((string)arguments["source"]!["path"]!).ShouldBe("/nao/existe/Counter.cs");
        var breakpoints = arguments["breakpoints"]!.AsArray();
        ((int)breakpoints[0]!["line"]!).ShouldBe(9);
        breakpoints[0]!["condition"].ShouldBeNull();
        ((string)breakpoints[1]!["condition"]!).ShouldBe("value == 2");
    }

    [Fact(DisplayName = "Deve ligar só os filtros de exceção não tratada que o adaptador anuncia")]
    [Trait("Category", "Success")]
    public async Task LaunchAsync_ShouldEnableUnhandledExceptionFilters()
    {
        // Arrange
        await using var adapter = new FakeDebugAdapter();
        await using var session = await StartAsync(adapter);

        // Act
        await session.LaunchAsync(Launch, NoBreakpoints, TestContext.Current.CancellationToken);

        // Assert
        var filters = adapter.Requests.Single(request => request.Command == "setExceptionBreakpoints").Arguments!["filters"]!.AsArray();
        filters.Select(node => (string)node!).ShouldBe(["user-unhandled"]);
    }

    [Fact(DisplayName = "Deve pular filtros de exceção e configurationDone quando o adaptador não os anuncia")]
    [Trait("Category", "Success")]
    public async Task LaunchAsync_MinimalAdapter_ShouldSkipOptionalSteps()
    {
        // Arrange
        await using var adapter = new FakeDebugAdapter { Capabilities = "{}" };
        await using var session = await StartAsync(adapter);

        // Act
        var result = await session.LaunchAsync(Launch, NoBreakpoints, TestContext.Current.CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        adapter.Commands.ShouldBe(["initialize", "launch"]);
    }

    [Fact(DisplayName = "Deve devolver o erro quando o adaptador recusa o launch")]
    [Trait("Category", "Failed")]
    public async Task LaunchAsync_Refused_ShouldReturnFailure()
    {
        // Arrange
        await using var adapter = new FakeDebugAdapter();
        adapter.Refused.Add("launch");
        await using var session = await StartAsync(adapter);

        // Act
        var result = await session.LaunchAsync(Launch, NoBreakpoints, TestContext.Current.CancellationToken);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Message.ShouldContain("launch");
    }

    [Fact(DisplayName = "Deve anexar ao processo pelo pid")]
    [Trait("Category", "Success")]
    public async Task AttachAsync_ShouldSendProcessId()
    {
        // Arrange
        await using var adapter = new FakeDebugAdapter();
        await using var session = await StartAsync(adapter);

        // Act
        var result = await session.AttachAsync(4242, NoBreakpoints, TestContext.Current.CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        ((int)adapter.Requests.Single(request => request.Command == "attach").Arguments!["processId"]!).ShouldBe(4242);
    }

    [Fact(DisplayName = "Deve devolver o erro quando o adaptador não sobe")]
    [Trait("Category", "Failed")]
    public async Task StartAsync_LauncherFails_ShouldReturnFailure()
    {
        // Arrange
        var launcher = Substitute.For<IDebugAdapterLauncher>();
        launcher.StartAsync(Arg.Any<CancellationToken>()).Returns(Error.NotFound("sem debugger", SharpDbgLauncher.NotFoundCode));

        // Act
        var result = await DebugSession.StartAsync(launcher, logger: null, TestContext.Current.CancellationToken);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(SharpDbgLauncher.NotFoundCode);
    }

    [Fact(DisplayName = "Deve fechar o adaptador quando o initialize é recusado")]
    [Trait("Category", "Failed")]
    public async Task StartAsync_InitializeRefused_ShouldDisposeAdapter()
    {
        // Arrange
        var adapter = new FakeDebugAdapter();
        adapter.Refused.Add("initialize");

        // Act
        var result = await DebugSession.StartAsync(adapter, logger: null, TestContext.Current.CancellationToken);

        // Assert
        result.IsFailure.ShouldBeTrue();
        adapter.Disposed.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve trazer a linha que o debugger aceitou para cada breakpoint")]
    [Trait("Category", "Success")]
    public async Task SetBreakpointsAsync_ShouldReturnAcceptedLines()
    {
        // Arrange
        await using var adapter = new FakeDebugAdapter();
        adapter.Bodies["setBreakpoints"] = """{"breakpoints":[{"verified":true,"line":10},{"verified":false,"message":"sem código"}]}""";
        await using var session = await StartAsync(adapter);

        // Act
        var result = await session.SetBreakpointsAsync("/nao/existe/A.cs", [new(9), new(30)], TestContext.Current.CancellationToken);

        // Assert
        result.Value.ShouldBe([new BreakpointState(10, true, null), new BreakpointState(30, false, "sem código")]);
    }

    [Theory(DisplayName = "Deve mandar cada comando de passo com a thread")]
    [Trait("Category", "Success")]
    [InlineData("continue")]
    [InlineData("next")]
    [InlineData("stepIn")]
    [InlineData("stepOut")]
    [InlineData("pause")]
    public async Task StepCommands_ShouldSendThreadId(string command)
    {
        // Arrange
        await using var adapter = new FakeDebugAdapter();
        await using var session = await StartAsync(adapter);
        Func<int, CancellationToken, Task<Result>> step = command switch
        {
            "continue" => session.ContinueAsync,
            "next" => session.StepOverAsync,
            "stepIn" => session.StepIntoAsync,
            "stepOut" => session.StepOutAsync,
            _ => session.PauseAsync,
        };

        // Act
        var result = await step(7, TestContext.Current.CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        ((int)adapter.Requests.Single(request => request.Command == command).Arguments!["threadId"]!).ShouldBe(7);
    }

    [Fact(DisplayName = "Deve ler threads, pilha, escopos, variáveis e avaliação")]
    [Trait("Category", "Success")]
    public async Task Inspection_ShouldMapResponses()
    {
        // Arrange
        await using var adapter = new FakeDebugAdapter();
        adapter.Bodies["threads"] = """{"threads":[{"id":1,"name":"Main Thread"}]}""";
        adapter.Bodies["stackTrace"] = """{"stackFrames":[{"id":5,"name":"App.dll!Counter.SumAsync(int count)","source":{"path":"/s/Counter.cs"},"line":9,"column":13},{"id":6,"name":"[Externo]","line":0,"column":0}]}""";
        adapter.Bodies["scopes"] = """{"scopes":[{"name":"Locals","variablesReference":11,"expensive":false}]}""";
        adapter.Bodies["variables"] = """{"variables":[{"name":"value","value":"1","type":"int","variablesReference":0},{"name":"list","value":"Count = 2","variablesReference":12}]}""";
        adapter.Bodies["evaluate"] = """{"result":"10","type":"int","variablesReference":0}""";
        await using var session = await StartAsync(adapter);
        var token = TestContext.Current.CancellationToken;

        // Act
        var threads = await session.ThreadsAsync(token);
        var frames = await session.StackTraceAsync(1, token);
        var scopes = await session.ScopesAsync(5, token);
        var variables = await session.VariablesAsync(11, token);
        var evaluation = await session.EvaluateAsync("value * 10", 5, token);

        // Assert
        threads.Value.ShouldBe([new DebugThread(1, "Main Thread")]);
        frames.Value.ShouldBe([new DebugFrame(5, "App.dll!Counter.SumAsync(int count)", "/s/Counter.cs", 9, 13), new DebugFrame(6, "[Externo]", null, 0, 0)]);
        scopes.Value.ShouldBe([new DebugScope("Locals", 11, false)]);
        variables.Value.ShouldNotBeNull().Select(variable => variable.HasChildren).ShouldBe([false, true]);
        evaluation.Value.ShouldBe(new DebugEvaluation("10", "int", 0));
        ((string)adapter.Requests.Single(request => request.Command == "evaluate").Arguments!["context"]!).ShouldBe("watch");
    }

    [Fact(DisplayName = "Deve trazer tipo, mensagem e pilha da exceção")]
    [Trait("Category", "Success")]
    public async Task ExceptionInfoAsync_ShouldMapDetails()
    {
        // Arrange
        await using var adapter = new FakeDebugAdapter();
        adapter.Bodies["exceptionInfo"] = """{"exceptionId":"CLR/System.InvalidOperationException","description":"falhou","breakMode":"unhandled","details":{"message":"Falha","typeName":"InvalidOperationException","fullTypeName":"System.InvalidOperationException","stackTrace":"   at P.M() in /s/P.cs:line 3"}}""";
        await using var session = await StartAsync(adapter);

        // Act
        var result = await session.ExceptionInfoAsync(1, TestContext.Current.CancellationToken);

        // Assert
        result.Value.ShouldNotBeNull();
        result.Value.TypeName.ShouldBe("System.InvalidOperationException");
        result.Value.Message.ShouldBe("Falha");
        result.Value.ThrowSite.ShouldBe(new SourceLocation("/s/P.cs", 3));
    }

    [Fact(DisplayName = "Deve ficar sem exceção quando o adaptador não suporta exceptionInfo")]
    [Trait("Category", "Failed")]
    public async Task ExceptionInfoAsync_Unsupported_ShouldReturnNull()
    {
        // Arrange
        await using var adapter = new FakeDebugAdapter { Capabilities = "{}" };
        await using var session = await StartAsync(adapter);

        // Act
        var result = await session.ExceptionInfoAsync(1, TestContext.Current.CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBeNull();
        adapter.Commands.ShouldNotContain("exceptionInfo");
    }

    [Fact(DisplayName = "Deve avisar parada, continuação e saída do programa pelos eventos")]
    [Trait("Category", "Success")]
    public async Task Events_ShouldBeRaised()
    {
        // Arrange
        await using var adapter = new FakeDebugAdapter();
        await using var session = await StartAsync(adapter);
        var stopped = new TaskCompletionSource<DebugStop>();
        var continued = new TaskCompletionSource<int?>();
        var output = new TaskCompletionSource<DebugOutput>();
        session.Stopped += stop => stopped.TrySetResult(stop);
        session.Continued += thread => continued.TrySetResult(thread);
        session.Output += text => output.TrySetResult(text);
        var timeout = TimeSpan.FromSeconds(10);
        var token = TestContext.Current.CancellationToken;

        // Act
        await adapter.SendEventAsync("stopped", """{"reason":"breakpoint","threadId":3,"allThreadsStopped":true}""");
        await adapter.SendEventAsync("continued", """{"threadId":3,"allThreadsContinued":true}""");
        await adapter.SendEventAsync("output", """{"category":"stdout","output":"Soma: 6\n"}""");
        await adapter.SendEventAsync("exited", """{"exitCode":3}""");
        await adapter.SendEventAsync("terminated");

        // Assert
        (await stopped.Task.WaitAsync(timeout, token)).ShouldBe(new DebugStop(DebugStopReason.Breakpoint, 3, null, null, true));
        (await continued.Task.WaitAsync(timeout, token)).ShouldBeNull();
        (await output.Task.WaitAsync(timeout, token)).ShouldBe(new DebugOutput("stdout", "Soma: 6\n"));
        (await session.Completion.WaitAsync(timeout, token)).ShouldBe(3);
    }

    [Fact(DisplayName = "Deve terminar a sessão quando o adaptador cai sem avisar")]
    [Trait("Category", "Failed")]
    public async Task Completion_AdapterCloses_ShouldEnd()
    {
        // Arrange
        await using var adapter = new FakeDebugAdapter();
        await using var session = await StartAsync(adapter);
        var ended = new TaskCompletionSource<int?>();
        session.Ended += code => ended.TrySetResult(code);

        // Act
        await adapter.CloseAsync();

        // Assert
        (await ended.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    [Fact(DisplayName = "Deve parar o programa com disconnect e terminar a sessão")]
    [Trait("Category", "Success")]
    public async Task StopAsync_ShouldDisconnectAndTerminate()
    {
        // Arrange
        await using var adapter = new FakeDebugAdapter();
        await using var session = await StartAsync(adapter);

        // Act
        await session.StopAsync(TestContext.Current.CancellationToken);

        // Assert
        ((bool)adapter.Requests.Single(request => request.Command == "disconnect").Arguments!["terminateDebuggee"]!).ShouldBeTrue();
        session.Completion.IsCompleted.ShouldBeTrue();
        (await session.Completion).ShouldBe(0);
    }

    [Theory(DisplayName = "Deve traduzir o motivo da parada do DAP")]
    [Trait("Category", "Success")]
    [InlineData("breakpoint", DebugStopReason.Breakpoint)]
    [InlineData("function breakpoint", DebugStopReason.Breakpoint)]
    [InlineData("step", DebugStopReason.Step)]
    [InlineData("exception", DebugStopReason.Exception)]
    [InlineData("pause", DebugStopReason.Pause)]
    [InlineData("entry", DebugStopReason.Entry)]
    [InlineData("algo novo", DebugStopReason.Other)]
    public void ReasonOf_ShouldMapDapReason(string reason, DebugStopReason expected)
    {
        // Act & Assert
        DebugSession.ReasonOf(reason).ShouldBe(expected);
    }
}