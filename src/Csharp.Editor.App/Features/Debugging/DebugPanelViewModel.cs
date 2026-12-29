using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Terminal;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Running;
using Csharp.Editor.Core.Testing;
using Csharp.Editor.Debugging.Adapter;
using Csharp.Editor.Debugging.Debugging;
using Csharp.Editor.Protocol.Dotnet;
using Csharp.Editor.Terminal.Sessions;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.App.Features.Debugging;

internal enum DebugState
{
    Idle,
    Starting,
    Running,
    Paused,
}

/// <summary>
/// Painel Depurar (Fase 1E, E3) e a sessão de depuração por trás dele. O programa roda num terminal da IDE
/// (o debugger pede com <c>runInTerminal</c>), para ter cores e entrada como no Executar. Eventos do
/// debugger chegam fora da UI thread e entram por <see cref="IUiDispatcher.Post"/>.
/// </summary>
internal sealed partial class DebugPanelViewModel : ObservableObject, ITestHostLauncher
{
    public const string ProgramTimeoutCode = "debug.program-timeout";

    private static readonly TimeSpan ProgramStartTimeout = TimeSpan.FromSeconds(30);
    private const int MaxOutputLines = 2000;

    private readonly IDebugAdapterLauncher _adapter;
    private readonly ITerminalLauncher _terminals;
    private readonly IUiDispatcher _ui;
    private readonly ILogger _logger;
    private DebugSession? _session;
    private DebugStop? _stop;
    private int _inspection;

    public DebugPanelViewModel(IDebugAdapterLauncher adapter, ITerminalLauncher terminals, BreakpointsViewModel breakpoints, IUiDispatcher ui, ILogger<DebugPanelViewModel> logger)
    {
        (_adapter, _terminals, Breakpoints, _ui, _logger) = (adapter, terminals, breakpoints, ui, logger);
        breakpoints.FileChanged += path => _ = SendBreakpointsAsync(path);
    }

    public BreakpointsViewModel Breakpoints { get; }

    /// <summary>Monta o programa a depurar a partir da configuração (MSBuild); trocado nos testes.</summary>
    public Func<RunConfiguration, CancellationToken, Task<Result<DebugLaunch>>> Resolve { get; set; } = new DebugLaunchResolver(new DotnetCli()).ResolveAsync;

    /// <summary>Abre um arquivo na linha (base 1) e marca onde o programa parou; dado pelo shell.</summary>
    public Func<string, ExecutionPoint, Task>? ShowLocation { get; set; }

    /// <summary>Tira a marca da linha parada de todos os arquivos; dado pelo shell.</summary>
    public Action? ClearLocation { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive), nameof(IsPaused), nameof(IsIdle))]
    public partial DebugState State { get; private set; }

    public bool IsActive => State != DebugState.Idle;

    public bool IsIdle => State == DebugState.Idle;

    public bool IsPaused => State == DebugState.Paused;

    /// <summary>Configuração depurada, para o título do painel.</summary>
    [ObservableProperty]
    public partial string? Title { get; private set; }

    [ObservableProperty]
    public partial string StatusText { get; private set; } = "Nenhuma sessão. Use Depurar na barra de execução.";

    public ObservableCollection<DebugThread> Threads { get; } = [];

    [ObservableProperty]
    public partial DebugThread? SelectedThread { get; set; }

    public ObservableCollection<FrameItem> Frames { get; } = [];

    [ObservableProperty]
    public partial FrameItem? SelectedFrame { get; set; }

    public ObservableCollection<VariableNode> Variables { get; } = [];

    public ObservableCollection<WatchItem> Watches { get; } = [];

    /// <summary>Texto da caixa de nova expressão observada.</summary>
    [ObservableProperty]
    public partial string NewWatch { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasException))]
    public partial ExceptionItem? Exception { get; private set; }

    public bool HasException => Exception is not null;

    /// <summary>Saída do debugger (e do programa, se ele não rodar no terminal).</summary>
    public ObservableCollection<string> Output { get; } = [];

    /// <summary>Terminal do programa depurado; um novo por sessão, a saída da anterior some ao depurar de novo.</summary>
    [ObservableProperty]
    public partial TerminalInstanceViewModel? Console { get; private set; }

    [ObservableProperty]
    public partial bool IsDebuggerSelected { get; set; } = true;

    [ObservableProperty]
    public partial bool IsConsoleSelected { get; set; }

    [ObservableProperty]
    public partial bool IsOutputSelected { get; set; }

    [ObservableProperty]
    public partial bool IsBreakpointsSelected { get; set; }

    [ObservableProperty]
    public partial string FontFamily { get; set; } = Settings.UserSettings.DefaultFontFamily;

    [ObservableProperty]
    public partial double FontSize { get; set; } = 13;

    /// <summary>Comandos do registro usados pelos botões do painel (preenchidos pelo shell da janela).</summary>
    [ObservableProperty]
    public partial System.Windows.Input.ICommand? ContinueCommand { get; set; }

    [ObservableProperty]
    public partial System.Windows.Input.ICommand? StepOverCommand { get; set; }

    [ObservableProperty]
    public partial System.Windows.Input.ICommand? StepIntoCommand { get; set; }

    [ObservableProperty]
    public partial System.Windows.Input.ICommand? StepOutCommand { get; set; }

    [ObservableProperty]
    public partial System.Windows.Input.ICommand? StopCommand { get; set; }

    [ObservableProperty]
    public partial System.Windows.Input.ICommand? AddWatchCommand { get; set; }

    [ObservableProperty]
    public partial System.Windows.Input.ICommand? GoToCommand { get; set; }

    [ObservableProperty]
    public partial System.Windows.Input.ICommand? RemoveBreakpointCommand { get; set; }

    public System.Windows.Input.ICommand? RemoveWatchCommand { get; set; }

    public System.Windows.Input.ICommand? OpenLink { get; set; }

    public TerminalLinkResolver? Links { get; set; }

    /// <summary>O estado mudou (comandos e botões mudam de disponibilidade).</summary>
    public event Action? StateChanged;

    /// <summary>O painel deve aparecer (o programa vai abrir no terminal dele).</summary>
    public event Action? ShowRequested;

    /// <summary>O terminal do programa ganhou o foco (copiar e colar valem para ele).</summary>
    public event Action<TerminalInstanceViewModel>? Focused;

    /// <summary>Última inspeção de uma parada (os testes aguardam por ela).</summary>
    public Task Inspecting { get; private set; } = Task.CompletedTask;

    /// <summary>Pid do programa que o terminal do painel abriu na sessão atual (o runInTerminal vem antes da resposta do launch).</summary>
    private int? _processId;

    /// <summary>
    /// Depura a configuração, já compilada: sobe o debugger, abre o programa no terminal do painel com os
    /// breakpoints habilitados e volta quando o debugger aceitou o <c>launch</c>.
    /// </summary>
    public async Task<Result> StartAsync(RunConfiguration configuration)
    {
        if (IsActive)
            await StopAsync();

        await CloseConsoleAsync();
        Reset();
        Title = configuration.DisplayName;
        SetState(DebugState.Starting, $"Iniciando {configuration.DisplayName}…");
        var launch = await Resolve(configuration, CancellationToken.None);
        if (launch.IsFailure)
            return Fail(launch.Error);

        return await LaunchAsync(configuration.DisplayName, launch.Value);
    }

    /// <summary>
    /// Depurar teste (Fase 1E, E3): o runner de testes pede o processo de teste (fora da UI thread). Abre a
    /// sessão no painel com o comando do runner e devolve o pid do processo.
    /// </summary>
    public Task<Result<int>> StartAsync(TestHostStart start, CancellationToken cancellationToken)
    {
        var started = new TaskCompletionSource<Result<int>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(() => _ = StartTestHostAsync(start, started));
        return started.Task.WaitAsync(cancellationToken);
    }

    private async Task StartTestHostAsync(TestHostStart start, TaskCompletionSource<Result<int>> started)
    {
        try
        {
            if (IsActive)
                await StopAsync();

            await CloseConsoleAsync();
            var program = start.Arguments.FirstOrDefault(argument => argument.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) ?? start.FileName;
            var title = $"Testes de {Path.GetFileNameWithoutExtension(program)}";
            Reset();
            Title = title;
            SetState(DebugState.Starting, $"Iniciando {title}…");
            _processId = null;
            var launch = new DebugLaunch(program, [], start.WorkingDirectory, start.Environment, [start.FileName, .. start.Arguments]);
            var launched = await LaunchAsync(title, launch);
            started.TrySetResult(launched.IsFailure ? launched.Error
                : _processId is { } processId ? processId
                : Error.Unavailable("O debugger não abriu o processo de teste."));
        }
        catch (Exception exception)
        {
            started.TrySetException(exception);
        }
    }

    private async Task CloseConsoleAsync()
    {
        if (Console is { } previous)
        {
            Console = null;
            await previous.CloseAsync();
        }
    }

    private async Task<Result> LaunchAsync(string title, DebugLaunch launch)
    {
        Console = CreateConsole(title);
        var started = await DebugSession.StartAsync(_adapter, _logger, CancellationToken.None, OpenProgramAsync);
        if (started.IsFailure)
            return Fail(started.Error);

        var session = _session = started.Value;
        session.Stopped += stop => _ui.Post(() => OnStopped(session, stop));
        session.Continued += _ => _ui.Post(() => OnContinued(session));
        session.Output += output => _ui.Post(() => AppendOutput(output.Text));
        session.Ended += code => _ui.Post(() => _ = OnEndedAsync(session, code));
        SetState(DebugState.Running, $"Depurando {title}");

        var launched = await session.LaunchAsync(launch, Breakpoints.Requests(), CancellationToken.None);
        if (launched.IsFailure && ReferenceEquals(_session, session))
        {
            await EndSessionAsync(session);
            return Fail(launched.Error);
        }

        return Result.Success();
    }

    public Task ContinueAsync() => ResumeAsync((session, thread) => session.ContinueAsync(thread, CancellationToken.None));

    public Task StepOverAsync() => ResumeAsync((session, thread) => session.StepOverAsync(thread, CancellationToken.None));

    public Task StepIntoAsync() => ResumeAsync((session, thread) => session.StepIntoAsync(thread, CancellationToken.None));

    public Task StepOutAsync() => ResumeAsync((session, thread) => session.StepOutAsync(thread, CancellationToken.None));

    /// <summary>Encerra o programa e a sessão; a saída fica no terminal.</summary>
    public async Task StopAsync()
    {
        if (_session is not { } session)
            return;

        await session.StopAsync(CancellationToken.None);
        if (Console is { } console)
            await console.StopAsync();

        await EndSessionAsync(session);
    }

    /// <summary>Fecha a solução ou sai: encerra a sessão e o terminal do programa.</summary>
    public async Task CloseAsync()
    {
        await StopAsync();
        if (Console is { } console)
        {
            Console = null;
            await console.CloseAsync();
        }

        Reset();
        Title = null;
        StatusText = "Nenhuma sessão. Use Depurar na barra de execução.";
    }

    public void AddWatch(string expression)
    {
        expression = expression.Trim();
        if (expression.Length == 0)
            return;

        var watch = new WatchItem(expression) { Remove = RemoveWatchCommand };
        Watches.Add(watch);
        NewWatch = string.Empty;
        if (IsPaused && _session is { } session)
            _ = EvaluateAsync(session, watch, SelectedFrame?.Frame.Id);
    }

    public void RemoveWatch(WatchItem watch) => Watches.Remove(watch);

    /// <summary>Mostra o painel no terminal do programa (o debugger pediu para abri-lo).</summary>
    public void ShowConsole() => (IsDebuggerSelected, IsConsoleSelected, IsOutputSelected, IsBreakpointsSelected) = (false, true, false, false);

    public void ShowDebugger() => (IsDebuggerSelected, IsConsoleSelected, IsOutputSelected, IsBreakpointsSelected) = (true, false, false, false);

    /// <summary>Painel ficou visível: com o console à vista, ele pega o foco.</summary>
    public void Show()
    {
        if (IsConsoleSelected)
            Console?.RequestFocus();
    }

    private TerminalInstanceViewModel CreateConsole(string title)
    {
        var console = new TerminalInstanceViewModel(_terminals, _ui, _logger)
        {
            FocusContext = CommandContexts.Run,
            FontFamily = FontFamily,
            FontSize = FontSize,
            RestartLabel = string.Empty,
            OpenLink = OpenLink,
            Links = Links,
            CustomTitle = title,
        };
        console.Focused += instance => Focused?.Invoke(instance);
        return console;
    }

    /// <summary>
    /// Pedido <c>runInTerminal</c> do debugger (fora da UI thread): abre o programa no terminal do painel e
    /// devolve o pid. O terminal só abre o processo quando a view mede o painel, por isso o painel aparece antes.
    /// </summary>
    private async Task<Result<int>> OpenProgramAsync(ProgramTerminalRequest request, CancellationToken cancellationToken)
    {
        var ready = new TaskCompletionSource<Task<ITerminalSession?>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(() =>
        {
            if (Console is not { } console)
            {
                ready.SetResult(null);
                return;
            }

            var environment = new Dictionary<string, string>(request.Environment, StringComparer.Ordinal) { ["DOTNET_NOLOGO"] = "1" };
            console.WorkingDirectory = request.WorkingDirectory;
            console.Program = new TerminalProgram(request.Arguments[0], [.. request.Arguments.Skip(1)], environment, Title ?? request.Title);
            ShowConsole();
            ShowRequested?.Invoke();
            console.Show();
            ready.SetResult(console.WhenStarted);
        });

        var started = await ready.Task.ConfigureAwait(false);
        if (started is null)
            return Error.Unavailable("A sessão de depuração foi encerrada.");

        try
        {
            var session = await started.WaitAsync(ProgramStartTimeout, cancellationToken).ConfigureAwait(false);
            if (session is null)
                return Error.Unavailable("O terminal não abriu o programa.");

            _processId = session.ProcessId;
            return session.ProcessId;
        }
        catch (TimeoutException)
        {
            return Error.Unavailable("O terminal não abriu o programa a tempo.", ProgramTimeoutCode);
        }
    }

    private async Task ResumeAsync(Func<DebugSession, int, Task<Result>> resume)
    {
        if (_session is not { } session || !IsPaused || (SelectedThread?.Id ?? _stop?.ThreadId) is not { } threadId)
            return;

        MarkRunning();
        var result = await resume(session, threadId);
        if (result.IsFailure)
            AppendOutput(result.Error.Message);
    }

    private void MarkRunning()
    {
        _inspection++;
        _stop = null;
        Exception = null;
        Frames.Clear();
        Variables.Clear();
        Threads.Clear();
        ClearLocation?.Invoke();
        SetState(DebugState.Running, $"Depurando {Title}");
    }

    private void OnContinued(DebugSession session)
    {
        if (ReferenceEquals(session, _session) && State == DebugState.Paused)
            MarkRunning();
    }

    private void OnStopped(DebugSession session, DebugStop stop)
    {
        if (!ReferenceEquals(session, _session))
            return;

        _stop = stop;
        var inspection = ++_inspection;
        SetState(DebugState.Paused, ReasonText(stop));
        Inspecting = InspectAsync(session, stop, inspection);
    }

    private static string ReasonText(DebugStop stop) => stop.Reason switch
    {
        DebugStopReason.Breakpoint => "Pausado no breakpoint",
        DebugStopReason.Step => "Pausado depois do passo",
        DebugStopReason.Exception => "Pausado na exceção",
        DebugStopReason.Pause => "Pausado",
        DebugStopReason.Entry => "Pausado na entrada",
        _ => "Pausado",
    };

    /// <summary>Threads, exceção e a pilha da thread que parou; o primeiro quadro com código é escolhido.</summary>
    private async Task InspectAsync(DebugSession session, DebugStop stop, int inspection)
    {
        var threads = await session.ThreadsAsync(CancellationToken.None);
        if (inspection != _inspection)
            return;

        Threads.Clear();
        foreach (var thread in threads.IsSuccess ? threads.Value : [])
            Threads.Add(thread);

        if (stop.Reason == DebugStopReason.Exception && stop.ThreadId is { } faulted)
        {
            var info = await session.ExceptionInfoAsync(faulted, CancellationToken.None);
            if (inspection != _inspection)
                return;

            if (info is { IsSuccess: true, Value: { } exception })
                Exception = new ExceptionItem(exception.TypeName ?? exception.Id, exception.Message ?? exception.Description ?? string.Empty, exception.ThrowSite);
        }

        _selectingThread = true;
        SelectedThread = Threads.FirstOrDefault(thread => thread.Id == stop.ThreadId) ?? Threads.FirstOrDefault();
        _selectingThread = false;
        await LoadFramesAsync(session, SelectedThread?.Id ?? stop.ThreadId, inspection, preferThrowSite: true);
    }

    private bool _selectingThread;
    private bool _selectingFrame;

    partial void OnSelectedThreadChanged(DebugThread? value)
    {
        if (_selectingThread || value is null || _session is not { } session || !IsPaused)
            return;

        var inspection = ++_inspection;
        Inspecting = LoadFramesAsync(session, value.Id, inspection, preferThrowSite: false);
    }

    private async Task LoadFramesAsync(DebugSession session, int? threadId, int inspection, bool preferThrowSite)
    {
        Frames.Clear();
        Variables.Clear();
        if (threadId is not { } thread)
            return;

        var frames = await session.StackTraceAsync(thread, CancellationToken.None);
        if (inspection != _inspection)
            return;

        if (frames.IsFailure)
        {
            AppendOutput(frames.Error.Message);
            return;
        }

        foreach (var frame in frames.Value)
            Frames.Add(new FrameItem(frame));

        var top = Frames.FirstOrDefault(frame => frame.HasSource);
        _selectingFrame = true;
        SelectedFrame = top ?? Frames.FirstOrDefault();
        _selectingFrame = false;

        // Num async Main, a exceção não tratada para no Main gerado: sem código do usuário na pilha, o
        // lugar certo é onde ela foi lançada.
        if (top is null && preferThrowSite && Exception?.Site is { } site)
            await ShowAsync(site.Path, new ExecutionPoint(site.Line, IsException: true));

        await LoadFrameAsync(session, SelectedFrame, inspection);
    }

    partial void OnSelectedFrameChanged(FrameItem? value)
    {
        if (_selectingFrame || value is null || _session is not { } session || !IsPaused)
            return;

        var inspection = ++_inspection;
        Inspecting = LoadFrameAsync(session, value, inspection);
    }

    /// <summary>Mostra a linha do quadro no editor, as variáveis dele e reavalia as expressões observadas.</summary>
    private async Task LoadFrameAsync(DebugSession session, FrameItem? frame, int inspection)
    {
        Variables.Clear();
        if (frame is null)
            return;

        if (frame.HasSource)
        {
            var isException = State == DebugState.Paused && _stop?.Reason == DebugStopReason.Exception && ReferenceEquals(frame, Frames.FirstOrDefault(item => item.HasSource));
            await ShowAsync(frame.Frame.Path!, new ExecutionPoint(frame.Frame.Line, isException));
        }

        var scopes = await session.ScopesAsync(frame.Frame.Id, CancellationToken.None);
        if (inspection != _inspection)
            return;

        if (scopes.IsSuccess)
        {
            Task<Result<IReadOnlyList<DebugVariable>>> Load(int reference) => session.VariablesAsync(reference, CancellationToken.None);
            var first = true;
            foreach (var scope in scopes.Value)
            {
                if (first && !scope.Expensive)
                {
                    var variables = await Load(scope.VariablesReference);
                    if (inspection != _inspection)
                        return;

                    foreach (var variable in variables.IsSuccess ? variables.Value : [])
                        Variables.Add(VariableNode.From(variable, Load));
                }
                else
                {
                    Variables.Add(new VariableNode(scope.Name, string.Empty, null, scope.VariablesReference, Load));
                }

                first = false;
            }
        }

        foreach (var watch in Watches)
            await EvaluateAsync(session, watch, frame.Frame.Id);
    }

    private static async Task EvaluateAsync(DebugSession session, WatchItem watch, int? frameId)
    {
        var result = await session.EvaluateAsync(watch.Expression, frameId, CancellationToken.None);
        (watch.Value, watch.Type, watch.IsError) = result.IsSuccess
            ? (result.Value.Result, result.Value.Type, false)
            : (result.Error.Message, null, true);
    }

    private Task ShowAsync(string path, ExecutionPoint point) => ShowLocation?.Invoke(path, point) ?? Task.CompletedTask;

    /// <summary>Com a sessão no ar, os breakpoints de um arquivo que mudaram vão de novo para o debugger.</summary>
    private async Task SendBreakpointsAsync(string path)
    {
        if (_session is not { } session || State == DebugState.Starting)
            return;

        var result = await session.SetBreakpointsAsync(path, Breakpoints.RequestsFor(path), CancellationToken.None);
        if (result.IsSuccess && ReferenceEquals(session, _session))
            Breakpoints.ApplyStatus(path, result.Value);
    }

    private async Task OnEndedAsync(DebugSession session, int? code)
    {
        if (!ReferenceEquals(session, _session))
            return;

        await EndSessionAsync(session);
        StatusText = code is { } value ? $"O processo terminou (código {value})." : "A depuração terminou.";
    }

    private async Task EndSessionAsync(DebugSession session)
    {
        if (!ReferenceEquals(session, _session))
            return;

        _session = null;
        _inspection++;
        _stop = null;
        Threads.Clear();
        Frames.Clear();
        Variables.Clear();
        ClearLocation?.Invoke();
        Breakpoints.ResetStatus();
        SetState(DebugState.Idle, "A depuração terminou.");
        await session.DisposeAsync();
    }

    private Result Fail(Error error)
    {
        AppendOutput(error.Message);
        SetState(DebugState.Idle, error.Message);
        return error;
    }

    private void Reset()
    {
        _inspection++;
        _stop = null;
        Exception = null;
        Threads.Clear();
        Frames.Clear();
        Variables.Clear();
        Output.Clear();
        foreach (var watch in Watches)
            (watch.Value, watch.Type, watch.IsError) = ("—", null, false);
    }

    private void AppendOutput(string text)
    {
        foreach (var line in text.TrimEnd('\n', '\r').Split('\n'))
            Output.Add(line.TrimEnd('\r'));

        while (Output.Count > MaxOutputLines)
            Output.RemoveAt(0);
    }

    private void SetState(DebugState state, string status)
    {
        StatusText = status;
        if (State == state)
            return;

        State = state;
        StateChanged?.Invoke();
    }

    partial void OnFontFamilyChanged(string value)
    {
        if (Console is { } console)
            console.FontFamily = value;
    }

    partial void OnFontSizeChanged(double value)
    {
        if (Console is { } console)
            console.FontSize = value;
    }
}