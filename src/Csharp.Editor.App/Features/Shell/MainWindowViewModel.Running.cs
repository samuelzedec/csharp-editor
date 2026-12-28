using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Running;
using Csharp.Editor.App.Features.Terminal;
using Csharp.Editor.Core.Running;

namespace Csharp.Editor.App.Features.Shell;

/// <summary>Compilar e executar (Fase 1E, E2): barra de execução, painel Executar e fonte "Build" de Problemas.</summary>
internal sealed partial class MainWindowViewModel
{
    private readonly BuildRunner _builds;

    /// <summary>Último terminal focado (do painel Terminal ou do Executar): copiar e colar valem para ele.</summary>
    private TerminalInstanceViewModel? _focusedTerminal;

    /// <summary>Painel Executar, no painel de baixo (Fase 1E, E2).</summary>
    public RunPanelViewModel RunPanel { get; }

    /// <summary>Compila a solução ou o projeto da barra; os testes aguardam por ele.</summary>
    public BuildRunner Builds => _builds;

    private void WireRunning()
    {
        RunPanel.Rerun = _commands.Command(CommandIds.RunRerun);
        RunPanel.SelectTab = _commands.Command(CommandIds.RunSelectTab);
        RunPanel.CloseTab = _commands.Command(CommandIds.RunCloseTab);
        RunPanel.OpenLink = _commands.Command(CommandIds.TerminalOpenLink);
        RunPanel.StopCommand = _commands.Command(CommandIds.RunStop);
        RunPanel.RerunCommand = _commands.Command(CommandIds.RunRerun);
        RunPanel.Links = Terminal.Links;
        RunPanel.RunningChanged += _commands.RefreshAvailability;
        RunPanel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RunPanelViewModel.ActiveTab))
                _commands.RefreshAvailability();
        };
        RunPanel.Emptied += () => ToolWindows.IsRunVisible = false;
        RunPanel.Focused += instance => _focusedTerminal = instance;
        Terminal.PaneFocused += instance => _focusedTerminal = instance;

        _builds.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(BuildRunner.IsBuilding))
                _commands.RefreshAvailability();
            else if (e.PropertyName == nameof(BuildRunner.ProgressText))
                StatusBar.BuildText = _builds.ProgressText;
        };
        _builds.Finished += (diagnostics, succeeded) =>
        {
            Problems.ApplyBuild(diagnostics);
            if (succeeded)
                return;

            Problems.IsBuildSelected = true;
            ToolWindows.ShowProblems();
        };
        Tests.BuildFinished += Problems.ApplyBuild;
        StatusBar.CancelBuild = _commands.Command(CommandIds.RunStop);

        RunBar.StartCommand = _commands.Command(CommandIds.RunStart);
        RunBar.DebugCommand = _commands.Command(CommandIds.RunDebug);
        RunBar.StopCommand = _commands.Command(CommandIds.RunStop);
        RunBar.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RunBarViewModel.Selected))
                _commands.RefreshAvailability();
        };
    }

    private void RegisterRunCommands()
    {
        void Register(string id, string title, Func<Task> execute, Func<bool> canExecute) =>
            _commands.Register(id, title, _ => execute(), _ => canExecute());

        Register(CommandIds.RunBuild, "Compilar a solução", BuildSolutionAsync, () => CanBuild && SolutionBuildTarget() is not null);
        Register(CommandIds.RunBuildProject, "Compilar o projeto selecionado", BuildSelectedProjectAsync, () => CanBuild && RunBar.Selected is not null);
        Register(CommandIds.RunStart, "Executar", StartSelectedAsync, () => CanBuild && RunBar.Selected is not null);
        Register(CommandIds.RunDebug, "Depurar", DebugSelectedAsync, () => CanDebug);
        Register(CommandIds.RunStop, "Parar", StopAsync, () => _builds.IsBuilding || DebugPanel.IsActive || RunPanel.CanStop || Tests.CanCancel);
        Register(CommandIds.RunRerun, "Executar de novo", RerunAsync, () => CanBuild && RunPanel.CanRerun);
        Register(CommandIds.ViewToggleRun, "Executar", () => Run(ToolWindows.ToggleRun), () => IsSolutionOpen);
        _commands.Register(
            CommandIds.RunSelectTab,
            "Selecionar aba do Executar",
            parameter => Run(() =>
            {
                if (parameter is RunTabViewModel tab)
                    RunPanel.Activate(tab);
            }),
            parameter => parameter is RunTabViewModel);
        _commands.Register(
            CommandIds.RunCloseTab,
            "Fechar aba do Executar",
            parameter => parameter is RunTabViewModel tab ? RunPanel.CloseAsync(tab) : RunPanel.ActiveTab is { } active ? RunPanel.CloseAsync(active) : Task.CompletedTask,
            parameter => parameter is RunTabViewModel || RunPanel.ActiveTab is not null);
    }

    private bool CanBuild => IsSolutionOpen && !_builds.IsBuilding;

    /// <summary>A solução aberta; numa pasta sem solução, o projeto escolhido na barra.</summary>
    private string? SolutionBuildTarget() => _host.Target?.SolutionPath ?? RunBar.Selected?.Project.ProjectPath;

    private async Task BuildSolutionAsync()
    {
        if (SolutionBuildTarget() is not { } path)
            return;

        await BuildAsync(path, _host.Target?.SolutionPath is not null ? "a solução" : Path.GetFileNameWithoutExtension(path));
    }

    private Task BuildSelectedProjectAsync() =>
        RunBar.Selected is { } selected ? BuildAsync(selected.Project.ProjectPath, selected.Project.Name) : Task.CompletedTask;

    /// <summary>Salva os arquivos abertos e compila, como o Rider: o build vê o que está no editor.</summary>
    private async Task<BuildOutcome> BuildAsync(string path, string label)
    {
        await Editor.SaveAllAsync();
        return await _builds.BuildAsync(path, label);
    }

    private Task StartSelectedAsync() => RunBar.Selected is { } selected ? StartAsync(selected) : Task.CompletedTask;

    private Task RerunAsync() => RunPanel.ActiveTab is { } tab ? StartAsync(tab.Configuration) : Task.CompletedTask;

    /// <summary>Compila o projeto e, sem erro, executa no painel Executar; com erro, Problemas mostra o build.</summary>
    private async Task StartAsync(RunConfiguration configuration)
    {
        if (await BuildAsync(configuration.Project.ProjectPath, configuration.Project.Name) != BuildOutcome.Succeeded)
            return;

        ToolWindows.ShowRun();
        await RunPanel.StartAsync(configuration);
    }

    /// <summary>
    /// Parar, como no Rider: cancela o build; sem build, encerra a depuração; sem ela, o processo da aba do
    /// Executar; sem processo, os testes.
    /// </summary>
    private Task StopAsync()
    {
        if (_builds.IsBuilding)
        {
            _builds.Cancel();
            return Task.CompletedTask;
        }

        if (DebugPanel.IsActive)
            return DebugPanel.StopAsync();

        if (RunPanel.CanStop)
            return RunPanel.StopAsync();

        Tests.Cancel();
        return Task.CompletedTask;
    }

    /// <summary>Terminal em que copiar e colar valem: o último focado, se ainda está aberto; senão o do painel Terminal.</summary>
    private TerminalInstanceViewModel? FocusedTerminal =>
        _focusedTerminal is { } focused && (RunPanel.Tabs.Any(tab => ReferenceEquals(tab.Terminal, focused)) || ReferenceEquals(DebugPanel.Console, focused) || Terminal.Tabs.Any(tab => tab.Panes.Contains(focused)))
            ? focused
            : Terminal.Active;
}