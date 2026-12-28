using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Debugging;
using Csharp.Editor.Core.Running;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Debugging.Debugging;

namespace Csharp.Editor.App.Features.Shell;

/// <summary>Depurar (Fase 1E, E3): breakpoints na margem, sessão com o SharpDbg e painel Depurar.</summary>
internal sealed partial class MainWindowViewModel
{
    /// <summary>Painel Depurar e a sessão de depuração, no painel de baixo.</summary>
    public DebugPanelViewModel DebugPanel { get; }

    /// <summary>Breakpoints da solução aberta.</summary>
    public BreakpointsViewModel Breakpoints => DebugPanel.Breakpoints;

    private void WireDebugging()
    {
        DebugPanel.ContinueCommand = _commands.Command(CommandIds.DebugContinue);
        DebugPanel.StepOverCommand = _commands.Command(CommandIds.DebugStepOver);
        DebugPanel.StepIntoCommand = _commands.Command(CommandIds.DebugStepInto);
        DebugPanel.StepOutCommand = _commands.Command(CommandIds.DebugStepOut);
        DebugPanel.StopCommand = _commands.Command(CommandIds.RunStop);
        DebugPanel.AddWatchCommand = _commands.Command(CommandIds.DebugAddWatch);
        DebugPanel.RemoveWatchCommand = _commands.Command(CommandIds.DebugRemoveWatch);
        DebugPanel.GoToCommand = _commands.Command(CommandIds.DebugGoTo);
        DebugPanel.RemoveBreakpointCommand = _commands.Command(CommandIds.DebugRemoveBreakpoint);
        DebugPanel.OpenLink = _commands.Command(CommandIds.TerminalOpenLink);
        DebugPanel.Links = Terminal.Links;
        DebugPanel.StateChanged += _commands.RefreshAvailability;
        DebugPanel.ShowRequested += ToolWindows.ShowDebug;
        DebugPanel.Focused += instance => _focusedTerminal = instance;
        DebugPanel.ShowLocation = ShowExecutionAsync;
        DebugPanel.ClearLocation = ClearExecution;

        Editor.Breakpoints = Breakpoints;
        Editor.ToggleBreakpoint = _commands.Command(CommandIds.DebugToggleBreakpoint);
        Editor.RemoveBreakpoint = _commands.Command(CommandIds.DebugRemoveBreakpoint);
    }

    private void RegisterDebugCommands()
    {
        void Register(string id, string title, Func<Task> execute, Func<bool> canExecute) =>
            _commands.Register(id, title, _ => execute(), _ => canExecute());

        Register(CommandIds.DebugContinue, "Continuar", DebugPanel.ContinueAsync, () => DebugPanel.IsPaused);
        Register(CommandIds.DebugStepOver, "Step over", DebugPanel.StepOverAsync, () => DebugPanel.IsPaused);
        Register(CommandIds.DebugStepInto, "Step into", DebugPanel.StepIntoAsync, () => DebugPanel.IsPaused);
        Register(CommandIds.DebugStepOut, "Step out", DebugPanel.StepOutAsync, () => DebugPanel.IsPaused);
        Register(CommandIds.ViewToggleDebug, "Depurar", () => Run(ToolWindows.ToggleDebug), () => IsSolutionOpen);
        _commands.Register(
            CommandIds.DebugToggleBreakpoint,
            "Alternar breakpoint",
            parameter => Run(() =>
            {
                if (BreakpointTarget(parameter) is { } location)
                    Breakpoints.Toggle(location.FilePath, location.Line);
            }),
            parameter => IsSolutionOpen && BreakpointTarget(parameter) is not null);
        _commands.Register(
            CommandIds.DebugRemoveBreakpoint,
            "Remover breakpoint",
            parameter => Run(() =>
            {
                if (parameter is Breakpoint breakpoint)
                    Breakpoints.Remove(breakpoint);
            }),
            parameter => parameter is Breakpoint);
        Register(CommandIds.DebugRemoveAllBreakpoints, "Remover todos os breakpoints", () => Run(Breakpoints.RemoveAll), () => Breakpoints.All.Count > 0);
        _commands.Register(
            CommandIds.DebugAddWatch,
            "Observar expressão",
            parameter => Run(() => DebugPanel.AddWatch(parameter as string ?? DebugPanel.NewWatch)),
            _ => true);
        _commands.Register(
            CommandIds.DebugRemoveWatch,
            "Parar de observar a expressão",
            parameter => Run(() =>
            {
                if (parameter is WatchItem watch)
                    DebugPanel.RemoveWatch(watch);
            }),
            parameter => parameter is WatchItem);
        _commands.Register(
            CommandIds.DebugGoTo,
            "Ir para o local",
            parameter => parameter switch
            {
                SourceLocation location => Editor.OpenAsync(location.Path, new TextPosition(location.Line - 1, 0)),
                Breakpoint breakpoint => Editor.OpenAsync(breakpoint.FilePath, new TextPosition(breakpoint.Line - 1, 0)),
                _ => Task.CompletedTask,
            },
            parameter => parameter is SourceLocation or Breakpoint);
    }

    /// <summary>Clique na margem traz o lugar; o comando sozinho usa a linha do cursor na aba C# ativa.</summary>
    private BreakpointLocation? BreakpointTarget(object? parameter) => parameter switch
    {
        BreakpointLocation location => location,
        _ when Editor.ActiveTab is { Review: null, LanguageId: not null } tab => new BreakpointLocation(tab.FilePath, tab.Caret.Line + 1),
        _ => null,
    };

    /// <summary>
    /// Depurar, como no Visual Studio: com o programa pausado, continua; sem sessão, compila e depura a
    /// configuração da barra.
    /// </summary>
    private bool CanDebug => DebugPanel.IsPaused || CanBuild && RunBar.Selected is not null && DebugPanel.IsIdle;

    private Task DebugSelectedAsync()
    {
        if (DebugPanel.IsPaused)
            return DebugPanel.ContinueAsync();

        return RunBar.Selected is { } selected ? DebugAsync(selected) : Task.CompletedTask;
    }

    /// <summary>Compila o projeto e, sem erro, depura no painel Depurar; com erro, Problemas mostra o build.</summary>
    private async Task DebugAsync(RunConfiguration configuration)
    {
        if (await BuildAsync(configuration.Project.ProjectPath, configuration.Project.Name) != Running.BuildOutcome.Succeeded)
            return;

        ToolWindows.ShowDebug();
        DebugPanel.ShowDebugger();
        var started = await DebugPanel.StartAsync(configuration);
        if (started.IsFailure)
            Toasts.Error(started.Error.Message);
    }

    /// <summary>Abre o arquivo na linha onde o programa parou e marca a linha (só uma marca na IDE inteira).</summary>
    private async Task ShowExecutionAsync(string path, ExecutionPoint point)
    {
        ClearExecution();
        if (await Editor.OpenAsync(path, new TextPosition(point.Line - 1, 0)) is { } tab)
            tab.Execution = point;
    }

    private void ClearExecution()
    {
        foreach (var tab in Editor.Tabs)
            tab.Execution = null;
    }
}