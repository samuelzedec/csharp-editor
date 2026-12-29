using Csharp.Editor.App.Features.Debugging;
using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Running;
using Csharp.Editor.Core.Testing;
using Csharp.Editor.Debugging.Debugging;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.UnitTests.App.Features.Shell;
using Csharp.Editor.UnitTests.App.Features.Terminal;
using Csharp.Editor.UnitTests.Debugging.Dap;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.UnitTests.App.Features.Debugging;

public sealed class DebugPanelViewModelTests : IAsyncDisposable
{
    private static readonly RunnableProject Console = new("Hello.Console", "/s/src/Hello.Console/Hello.Console.csproj", ["net11.0"], IsWeb: false, []);

    private static readonly DebugLaunch Launch = new("/s/bin/Hello.Console.dll", [], "/s/src/Hello.Console", new Dictionary<string, string>());

    private readonly FakeDebugAdapter _adapter = new();
    private readonly FakeTerminalLauncher _terminals = new();
    private readonly InMemoryBreakpointStore _store = new();
    private readonly List<(string Path, ExecutionPoint Point)> _shown = [];
    private readonly DebugPanelViewModel _panel;
    private int _cleared;

    public DebugPanelViewModelTests()
    {
        var breakpoints = new BreakpointsViewModel(_store, new EditorWorkspaceViewModel(new DocumentSyncFeature()), TimeSpan.Zero);
        _panel = new DebugPanelViewModel(_adapter, _terminals, breakpoints, new ShellHarness.InlineDispatcher(), NullLogger<DebugPanelViewModel>.Instance)
        {
            Resolve = (_, _) => Task.FromResult<Result<DebugLaunch>>(Launch),
            ShowLocation = (path, point) =>
            {
                _shown.Add((path, point));
                return Task.CompletedTask;
            },
            ClearLocation = () => _cleared++,
        };
        _adapter.Bodies["threads"] = """{"threads":[{"id":1,"name":"Main Thread"}]}""";
        _adapter.Bodies["stackTrace"] = """{"stackFrames":[{"id":6,"name":"[Externo]","line":0,"column":0},{"id":5,"name":"Hello.Console.dll!Counter.SumAsync(int count)","source":{"path":"/s/Counter.cs"},"line":9,"column":13}]}""";
        _adapter.Bodies["scopes"] = """{"scopes":[{"name":"Locals","variablesReference":11,"expensive":false},{"name":"Statics","variablesReference":12,"expensive":true}]}""";
        _adapter.Bodies["variables"] = """{"variables":[{"name":"value","value":"1","type":"int","variablesReference":0}]}""";
        _adapter.Bodies["evaluate"] = """{"result":"6","type":"int","variablesReference":0}""";
    }

    public async ValueTask DisposeAsync()
    {
        await _panel.CloseAsync();
        await _adapter.DisposeAsync();
    }

    private Task<Result> StartAsync() => _panel.StartAsync(new RunConfiguration(Console, "net11.0", null));

    private async Task StopAtBreakpointAsync()
    {
        await _adapter.SendEventAsync("stopped", """{"reason":"breakpoint","threadId":1,"allThreadsStopped":true}""");
        await WaitUntilAsync(() => _panel.IsPaused);
        await _panel.Inspecting;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition())
            await Task.Delay(10, timeout.Token);
    }

    [Fact(DisplayName = "Deve subir o debugger pedindo o terminal da IDE e ficar depurando a configuração")]
    [Trait("Category", "Success")]
    public async Task StartAsync_Configuration_ShouldLaunchWithIntegratedTerminal()
    {
        // Act
        var result = await StartAsync();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        _panel.State.ShouldBe(DebugState.Running);
        _panel.Title.ShouldBe("Hello.Console");
        var initialize = _adapter.Requests.First(request => request.Command == "initialize");
        ((bool?)initialize.Arguments!["supportsRunInTerminalRequest"]).ShouldBe(true);
        var launch = _adapter.Requests.First(request => request.Command == "launch");
        ((string?)launch.Arguments!["console"]).ShouldBe("integratedTerminal");
    }

    [Fact(DisplayName = "Deve abrir o programa no console do painel quando o debugger pede runInTerminal e devolver o pid")]
    [Trait("Category", "Success")]
    public async Task RunInTerminal_Request_ShouldStartConsoleAndAnswerPid()
    {
        // Arrange
        await StartAsync();
        var shown = 0;
        _panel.ShowRequested += () => shown++;

        // Act
        var directory = System.Text.Json.JsonSerializer.Serialize(AppContext.BaseDirectory);
        await _adapter.SendRawAsync("""{"seq":90,"type":"request","command":"runInTerminal","arguments":{"kind":"integrated","cwd":""" + directory + ""","args":["/sdk/dotnet","/s/bin/Hello.Console.dll","--sum"],"env":{"DOTNET_DefaultDiagnosticPortSuspend":"1","VAZIO":null}}}""");
        await WaitUntilAsync(() => _panel.Console?.Program is not null);
        _panel.Console!.ViewportChanged(100, 30);
        var response = await _adapter.WaitForAsync("response:runInTerminal");

        // Assert
        shown.ShouldBe(1);
        _panel.IsConsoleSelected.ShouldBeTrue();
        var options = _terminals.Started.ShouldHaveSingleItem().Options;
        options.Shell.ShouldBe("/sdk/dotnet");
        options.Arguments.ShouldBe(["/s/bin/Hello.Console.dll", "--sum"]);
        options.WorkingDirectory.ShouldBe(AppContext.BaseDirectory);
        options.Environment.ShouldNotBeNull();
        options.Environment["DOTNET_DefaultDiagnosticPortSuspend"].ShouldBe("1");
        options.Environment.ContainsKey("VAZIO").ShouldBeFalse();
        var message = response.Arguments!.AsObject();
        ((bool?)message["success"]).ShouldBe(true);
        ((int?)message["body"]!["processId"]).ShouldBe(4321);
    }

    [Fact(DisplayName = "Deve abrir o processo de teste pedido pelo runner no console, com o comando dele, e devolver o pid")]
    [Trait("Category", "Success")]
    public async Task StartAsync_TestHost_ShouldRunCommandAndReturnPid()
    {
        // Arrange
        var directory = AppContext.BaseDirectory;
        _adapter.Handler = async request =>
        {
            switch (request.Command)
            {
                case "initialize":
                    await _adapter.RespondAsync(request, _adapter.Capabilities);
                    await _adapter.SendEventAsync("initialized");
                    break;
                case "launch":
                    // O SharpDbg pede o runInTerminal antes de responder o launch.
                    _ = Task.Run(async () =>
                    {
                        await _adapter.SendRawAsync("""{"seq":91,"type":"request","command":"runInTerminal","arguments":{"cwd":"/outro","args":["/sdk/dotnet","Tests.dll"],"env":{"DOTNET_DefaultDiagnosticPortSuspend":"1"}}}""");
                        await WaitUntilAsync(() => _panel.Console?.Program is not null);
                        _panel.Console!.ViewportChanged(100, 30);
                        await _adapter.WaitForAsync("response:runInTerminal");
                        await _adapter.RespondAsync(request);
                    });
                    break;
                default:
                    await _adapter.RespondAsync(request, _adapter.Bodies.GetValueOrDefault(request.Command));
                    break;
            }
        };
        var start = new TestHostStart("dotnet", ["exec", "/s/bin/Tests.dll", "--server", "jsonrpc"], directory, new Dictionary<string, string> { ["EXTRA"] = "1" });

        // Act
        var started = await _panel.StartAsync(start, TestContext.Current.CancellationToken);

        // Assert
        started.IsSuccess.ShouldBeTrue(started.IsFailure ? started.Error.Message : null);
        started.Value.ShouldBe(4321);
        _panel.Title.ShouldBe("Testes de Tests");
        var options = _terminals.Started.ShouldHaveSingleItem().Options;
        options.Shell.ShouldBe("dotnet");
        options.Arguments.ShouldBe(["exec", "/s/bin/Tests.dll", "--server", "jsonrpc"]);
        options.WorkingDirectory.ShouldBe(directory);
        options.Environment.ShouldNotBeNull();
        options.Environment["EXTRA"].ShouldBe("1");
        options.Environment["DOTNET_DefaultDiagnosticPortSuspend"].ShouldBe("1");
        var launch = _adapter.Requests.First(request => request.Command == "launch");
        ((string?)launch.Arguments!["program"]).ShouldBe("/s/bin/Tests.dll");
    }

    [Fact(DisplayName = "Deve pausar, mostrar a pilha, a linha do primeiro quadro com código e as variáveis locais")]
    [Trait("Category", "Success")]
    public async Task Stopped_Breakpoint_ShouldInspectFirstSourceFrame()
    {
        // Arrange
        await StartAsync();
        _panel.AddWatch("total");

        // Act
        await StopAtBreakpointAsync();

        // Assert
        _panel.StatusText.ShouldBe("Pausado no breakpoint");
        _panel.Threads.ShouldHaveSingleItem().Name.ShouldBe("Main Thread");
        _panel.Frames.Count.ShouldBe(2);
        _panel.SelectedFrame.ShouldNotBeNull().Name.ShouldBe("Counter.SumAsync(int count)");
        _shown.ShouldBe([("/s/Counter.cs", new ExecutionPoint(9, IsException: false))]);
        _panel.Variables.Select(variable => variable.Name).ShouldBe(["value", "Statics"]);
        var watch = _panel.Watches.ShouldHaveSingleItem();
        (watch.Value, watch.Type, watch.IsError).ShouldBe(("6", (string?)"int", false));
    }

    [Fact(DisplayName = "Deve continuar a thread que parou, limpar a pilha e tirar a marca da linha")]
    [Trait("Category", "Success")]
    public async Task ContinueAsync_Paused_ShouldResumeAndClear()
    {
        // Arrange
        await StartAsync();
        await StopAtBreakpointAsync();

        // Act
        await _panel.ContinueAsync();
        var request = await _adapter.WaitForAsync("continue");

        // Assert
        ((int?)request.Arguments!["threadId"]).ShouldBe(1);
        _panel.State.ShouldBe(DebugState.Running);
        _panel.Frames.ShouldBeEmpty();
        _panel.Variables.ShouldBeEmpty();
        _cleared.ShouldBeGreaterThan(0);
    }

    [Fact(DisplayName = "Deve mostrar a exceção e o lugar onde ela foi lançada quando a pilha não tem código do usuário")]
    [Trait("Category", "Success")]
    public async Task Stopped_UnhandledWithoutSource_ShouldShowThrowSite()
    {
        // Arrange
        _adapter.Bodies["stackTrace"] = """{"stackFrames":[{"id":6,"name":"Hello.Console.dll!Program.<Main>(string[] args)","line":0,"column":0}]}""";
        _adapter.Bodies["exceptionInfo"] = """{"exceptionId":"System.InvalidOperationException","description":"falhou","breakMode":"unhandled","details":{"message":"Falha de propósito","typeName":"System.InvalidOperationException","stackTrace":"   at Program.Main(String[] args) in /s/Program.cs:line 19"}}""";
        await StartAsync();

        // Act
        await _adapter.SendEventAsync("stopped", """{"reason":"exception","threadId":1,"allThreadsStopped":true}""");
        await WaitUntilAsync(() => _panel.IsPaused);
        await _panel.Inspecting;

        // Assert
        var exception = _panel.Exception.ShouldNotBeNull();
        exception.Message.ShouldBe("Falha de propósito");
        _shown.ShouldBe([("/s/Program.cs", new ExecutionPoint(19, IsException: true))]);
    }

    [Fact(DisplayName = "Deve reenviar os breakpoints do arquivo durante a sessão e marcar o que o debugger aceitou")]
    [Trait("Category", "Success")]
    public async Task ToggleBreakpoint_DuringSession_ShouldSendAndApplyStatus()
    {
        // Arrange
        _adapter.Bodies["setBreakpoints"] = """{"breakpoints":[{"verified":true,"line":9}]}""";
        await StartAsync();

        // Act
        _panel.Breakpoints.Toggle("/s/Counter.cs", 9);
        await WaitUntilAsync(() => _panel.Breakpoints.All[0].Status != BreakpointStatus.Unknown);

        // Assert
        var request = _adapter.Requests.Last(request => request.Command == "setBreakpoints");
        ((string?)request.Arguments!["source"]!["path"]).ShouldEndWith("Counter.cs");
        ((int?)request.Arguments["breakpoints"]![0]!["line"]).ShouldBe(9);
        _panel.Breakpoints.All[0].Status.ShouldBe(BreakpointStatus.Verified);
    }

    [Fact(DisplayName = "Deve voltar a ficar sem sessão com o código de saída quando o programa termina")]
    [Trait("Category", "Success")]
    public async Task Ended_ProgramExited_ShouldGoIdleWithExitCode()
    {
        // Arrange
        await StartAsync();

        // Act
        await _adapter.SendEventAsync("exited", """{"exitCode":3}""");
        await _adapter.SendEventAsync("terminated");
        await WaitUntilAsync(() => _panel.IsIdle);

        // Assert
        _panel.StatusText.ShouldBe("O processo terminou (código 3).");
    }

    [Fact(DisplayName = "Deve encerrar o programa pelo debugger ao parar")]
    [Trait("Category", "Success")]
    public async Task StopAsync_Running_ShouldDisconnectAndGoIdle()
    {
        // Arrange
        await StartAsync();

        // Act
        await _panel.StopAsync();

        // Assert
        var disconnect = _adapter.Requests.Last(request => request.Command == "disconnect");
        ((bool?)disconnect.Arguments!["terminateDebuggee"]).ShouldBe(true);
        _panel.IsIdle.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve falhar sem sessão quando o debugger recusa o launch")]
    [Trait("Category", "Failed")]
    public async Task StartAsync_LaunchRefused_ShouldFailAndGoIdle()
    {
        // Arrange
        _adapter.Refused.Add("launch");

        // Act
        var result = await StartAsync();

        // Assert
        result.IsFailure.ShouldBeTrue();
        _panel.IsIdle.ShouldBeTrue();
    }

    [Fact(DisplayName = "Não deve observar expressão vazia")]
    [Trait("Category", "Failed")]
    public void AddWatch_Blank_ShouldIgnore()
    {
        // Act
        _panel.AddWatch("   ");

        // Assert
        _panel.Watches.ShouldBeEmpty();
    }
}