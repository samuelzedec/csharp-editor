using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Terminal;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Running;
using Csharp.Editor.Debugging.Running;
using Csharp.Editor.Terminal.Sessions;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.App.Features.Running;

/// <summary>
/// Painel Executar (Fase 1E, E2): uma aba por configuração executada, cada uma com o processo num PTY
/// (ADR-0014), para manter cores e aceitar entrada. <see cref="ActiveTab"/> é a que Parar e Repetir usam.
/// </summary>
internal sealed partial class RunPanelViewModel(ITerminalLauncher launcher, IUiDispatcher ui, ILogger<RunPanelViewModel> logger) : ObservableObject
{
    public ObservableCollection<RunTabViewModel> Tabs { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStop), nameof(CanRerun))]
    public partial RunTabViewModel? ActiveTab { get; private set; }

    [ObservableProperty]
    public partial string FontFamily { get; set; } = Settings.UserSettings.DefaultFontFamily;

    [ObservableProperty]
    public partial double FontSize { get; set; } = 13;

    /// <summary>Comandos do registro usados pelos botões e pelo aviso de saída (preenchidos pelo shell da janela).</summary>
    public System.Windows.Input.ICommand? Rerun { get; set; }

    public System.Windows.Input.ICommand? SelectTab { get; set; }

    public System.Windows.Input.ICommand? CloseTab { get; set; }

    public System.Windows.Input.ICommand? OpenLink { get; set; }

    [ObservableProperty]
    public partial System.Windows.Input.ICommand? StopCommand { get; set; }

    [ObservableProperty]
    public partial System.Windows.Input.ICommand? RerunCommand { get; set; }

    public TerminalLinkResolver? Links { get; set; }

    /// <summary>Caminho do <c>dotnet</c> para o PTY; resolvido uma vez, fora da UI thread.</summary>
    public Func<string> Dotnet { get; set; } = Csharp.Editor.Protocol.Dotnet.DotnetHost.Find;

    /// <summary>Algum processo começou ou terminou (botões e comandos mudam de estado).</summary>
    public event Action? RunningChanged;

    /// <summary>A última aba foi fechada: o painel deve sumir.</summary>
    public event Action? Emptied;

    /// <summary>A view de um processo ganhou o foco (copiar e colar valem para ele).</summary>
    public event Action<TerminalInstanceViewModel>? Focused;

    public bool CanStop => ActiveTab?.IsRunning == true;

    public bool CanRerun => ActiveTab is not null;

    public bool IsAnyRunning => Tabs.Any(tab => tab.IsRunning);

    /// <summary>
    /// Executa <paramref name="configuration"/>: na aba dela se já existe (parando o processo anterior),
    /// senão numa aba nova. O processo só abre quando a view mede o tamanho do painel.
    /// </summary>
    public async Task<RunTabViewModel> StartAsync(RunConfiguration configuration)
    {
        var dotnet = await Task.Run(Dotnet);
        var command = RunCommand.For(configuration, dotnet);
        var tab = Tabs.FirstOrDefault(existing => existing.Configuration.Selection == configuration.Selection);
        if (tab is null)
        {
            tab = new RunTabViewModel(configuration, CreateTerminal(command, configuration)) { Select = SelectTab, Close = CloseTab };
            tab.Terminal.ProcessExited += _ => OnExited(tab);
            Tabs.Add(tab);
            Activate(tab);
            SetRunning(tab, true);
            tab.Terminal.Show();
            return tab;
        }

        tab.Configuration = configuration;
        Configure(tab.Terminal, command, configuration);
        Activate(tab);
        SetRunning(tab, true);
        await tab.Terminal.RestartAsync();
        return tab;
    }

    /// <summary>Executa de novo a configuração da aba ativa.</summary>
    public Task RerunAsync() => ActiveTab is { } tab ? StartAsync(tab.Configuration) : Task.CompletedTask;

    /// <summary>Encerra a árvore de processos da aba ativa; a saída fica na tela.</summary>
    public Task StopAsync() => ActiveTab is { IsRunning: true } tab ? tab.Terminal.StopAsync() : Task.CompletedTask;

    public void Activate(RunTabViewModel tab)
    {
        if (!Tabs.Contains(tab))
            return;

        foreach (var other in Tabs)
            other.IsActive = ReferenceEquals(other, tab);

        ActiveTab = tab;
        tab.Terminal.RequestFocus();
    }

    /// <summary>Painel ficou visível: foca o processo da aba ativa.</summary>
    public void Show() => ActiveTab?.Terminal.RequestFocus();

    /// <summary>Fecha uma aba e encerra o processo dela.</summary>
    public async Task CloseAsync(RunTabViewModel tab)
    {
        var index = Tabs.IndexOf(tab);
        if (index < 0)
            return;

        Tabs.Remove(tab);
        if (Tabs.Count == 0)
        {
            ActiveTab = null;
            Emptied?.Invoke();
        }
        else if (ReferenceEquals(ActiveTab, tab))
        {
            Activate(Tabs[Math.Min(index, Tabs.Count - 1)]);
        }

        SetRunning(tab, false);
        await tab.Terminal.CloseAsync();
    }

    /// <summary>Fecha tudo e encerra os processos (fechar a solução ou sair).</summary>
    public async Task CloseAllAsync()
    {
        var tabs = Tabs.ToList();
        Tabs.Clear();
        ActiveTab = null;
        foreach (var tab in tabs)
        {
            SetRunning(tab, false);
            await tab.Terminal.CloseAsync();
        }
    }

    private TerminalInstanceViewModel CreateTerminal(RunCommand command, RunConfiguration configuration)
    {
        var terminal = new TerminalInstanceViewModel(launcher, ui, logger)
        {
            FocusContext = CommandContexts.Run,
            FontFamily = FontFamily,
            FontSize = FontSize,
            RestartLabel = "Executar de novo",
            Restart = Rerun,
            OpenLink = OpenLink,
            Links = Links,
        };
        Configure(terminal, command, configuration);
        terminal.Focused += instance => Focused?.Invoke(instance);
        return terminal;
    }

    private static void Configure(TerminalInstanceViewModel terminal, RunCommand command, RunConfiguration configuration)
    {
        terminal.WorkingDirectory = command.WorkingDirectory;
        terminal.Program = new TerminalProgram(command.Program, command.Arguments, Environment, configuration.Project.Name);
        terminal.CustomTitle = configuration.DisplayName;
    }

    /// <summary>Sem o "Welcome to .NET" e sem o logger de terminal do MSBuild, que não tem o que mostrar aqui.</summary>
    private static readonly IReadOnlyDictionary<string, string> Environment = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["DOTNET_NOLOGO"] = "1",
    };

    private void OnExited(RunTabViewModel tab) => SetRunning(tab, false);

    private void SetRunning(RunTabViewModel tab, bool running)
    {
        if (tab.IsRunning == running)
            return;

        tab.IsRunning = running;
        OnPropertyChanged(nameof(CanStop));
        OnPropertyChanged(nameof(IsAnyRunning));
        RunningChanged?.Invoke();
    }

    partial void OnFontFamilyChanged(string value)
    {
        foreach (var tab in Tabs)
            tab.Terminal.FontFamily = value;
    }

    partial void OnFontSizeChanged(double value)
    {
        foreach (var tab in Tabs)
            tab.Terminal.FontSize = value;
    }
}