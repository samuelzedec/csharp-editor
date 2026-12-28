using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Terminal.Sessions;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.App.Features.Terminal;

/// <summary>
/// Painel do terminal integrado (Fase 1C, E3/E4): abas, cada uma com um shell ou dois lado a lado.
/// <see cref="Active"/> é o terminal focado: copiar, colar, fechar e reiniciar valem para ele.
/// </summary>
internal sealed partial class TerminalPanelViewModel(ITerminalLauncher launcher, IUiDispatcher ui, ILogger<TerminalPanelViewModel> logger) : ObservableObject
{
    public ObservableCollection<TerminalTabViewModel> Tabs { get; } = [];

    [ObservableProperty]
    public partial TerminalTabViewModel? ActiveTab { get; private set; }

    [ObservableProperty]
    public partial TerminalInstanceViewModel? Active { get; private set; }

    [ObservableProperty]
    public partial string FontFamily { get; set; } = Settings.UserSettings.DefaultFontFamily;

    [ObservableProperty]
    public partial double FontSize { get; set; } = 13;

    /// <summary>Raiz da solução ou pasta aberta; terminais novos começam ali.</summary>
    public string? WorkingDirectory { get; set; }

    /// <summary>Comandos do registro usados pelos botões (preenchidos pelo shell da janela).</summary>
    public System.Windows.Input.ICommand? Restart { get; set; }

    public System.Windows.Input.ICommand? SelectTab { get; set; }

    public System.Windows.Input.ICommand? OpenLink { get; set; }

    /// <summary>Compartilhado entre os terminais: o cache de arquivos achados vale para todos.</summary>
    public TerminalLinkResolver Links { get; } = new();

    public System.Windows.Input.ICommand? CloseTab { get; set; }

    [ObservableProperty]
    public partial System.Windows.Input.ICommand? NewCommand { get; set; }

    [ObservableProperty]
    public partial System.Windows.Input.ICommand? SplitCommand { get; set; }

    /// <summary>A última aba foi fechada: o painel deve sumir.</summary>
    public event Action? Emptied;

    /// <summary>Começou a renomear um terminal: a view foca o campo do nome dele.</summary>
    public event Action<TerminalInstanceViewModel>? RenameStarted;

    public bool CanSplit => ActiveTab?.CanSplit == true;

    /// <summary>Painel ficou visível: garante uma aba e foca o terminal ativo.</summary>
    public void Show()
    {
        if (Tabs.Count == 0)
            NewTab();
        else
            Active?.RequestFocus();
    }

    public TerminalInstanceViewModel NewTab()
    {
        var instance = CreateInstance();
        var tab = new TerminalTabViewModel(instance);
        Tabs.Add(tab);
        Activate(tab, instance);
        instance.Show();
        return instance;
    }

    /// <summary>
    /// Aba nova com nome próprio que, assim que o shell abre, recebe uma linha como se fosse digitada
    /// (<paramref name="input"/> recebe o nome do shell, para usar as aspas dele). O shell continua
    /// aberto quando o programa termina.
    /// </summary>
    /// <remarks>O shell só abre depois que a view mede o tamanho, então ele nunca começa antes da assinatura.</remarks>
    public TerminalInstanceViewModel NewTab(string title, Func<string, string> input)
    {
        var instance = NewTab();
        instance.CustomTitle = title;
        instance.PropertyChanged += OnStarted;
        return instance;

        void OnStarted(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(TerminalInstanceViewModel.Session) || instance.Session is not { } session)
                return;

            instance.PropertyChanged -= OnStarted;
            instance.Send(System.Text.Encoding.UTF8.GetBytes(input(session.ShellName)));
        }
    }

    /// <summary>Divide a aba ativa: um shell novo ao lado do atual.</summary>
    public TerminalInstanceViewModel? Split()
    {
        if (ActiveTab is not { CanSplit: true } tab)
            return null;

        var instance = CreateInstance();
        tab.Add(instance);
        Activate(tab, instance);
        instance.Show();
        return instance;
    }

    public void ActivateTab(TerminalTabViewModel tab)
    {
        if (Tabs.Contains(tab))
            Activate(tab, tab.Panes.Contains(Active!) ? Active : tab.Panes[0]);
    }

    /// <summary>Clique no chip de um terminal: vira o ativo (e a aba dele também).</summary>
    public void ActivatePane(TerminalInstanceViewModel instance)
    {
        if (TabOf(instance) is { } tab)
            Activate(tab, instance);
    }

    /// <summary>Fecha o terminal focado (só o shell dele); a aba some junto com o último terminal.</summary>
    public Task CloseActiveAsync() => Active is { } instance ? CloseAsync(instance) : Task.CompletedTask;

    /// <summary>Fecha um terminal (× do chip ou atalho); o outro da divisão continua.</summary>
    public async Task CloseAsync(TerminalInstanceViewModel instance)
    {
        if (TabOf(instance) is not { } tab)
            return;

        tab.Remove(instance);
        if (tab.Panes.Count == 0)
            RemoveTab(tab);
        else if (ReferenceEquals(Active, instance) || ReferenceEquals(ActiveTab, tab))
            Activate(tab, tab.Panes[0]);

        await instance.CloseAsync();
    }

    /// <summary>Fecha tudo (fechar a solução ou sair).</summary>
    public async Task CloseAllAsync()
    {
        var panes = Tabs.SelectMany(tab => tab.Panes).ToList();
        Tabs.Clear();
        (ActiveTab, Active) = (null, null);
        OnPropertyChanged(nameof(CanSplit));
        foreach (var pane in panes)
            await pane.CloseAsync();
    }

    public void BeginRename()
    {
        if (Active is not { } instance)
            return;

        instance.BeginRename();
        RenameStarted?.Invoke(instance);
    }

    public TerminalInstanceViewModel? Renaming => Tabs.SelectMany(tab => tab.Panes).FirstOrDefault(pane => pane.IsRenaming);

    private TerminalTabViewModel? TabOf(TerminalInstanceViewModel instance) => Tabs.FirstOrDefault(tab => tab.Panes.Contains(instance));

    private void RemoveTab(TerminalTabViewModel tab)
    {
        var index = Tabs.IndexOf(tab);
        Tabs.Remove(tab);
        if (Tabs.Count == 0)
        {
            (ActiveTab, Active) = (null, null);
            OnPropertyChanged(nameof(CanSplit));
            Emptied?.Invoke();
            return;
        }

        if (ReferenceEquals(ActiveTab, tab))
        {
            var next = Tabs[Math.Min(index, Tabs.Count - 1)];
            Activate(next, next.Panes[0]);
        }
    }

    private TerminalInstanceViewModel CreateInstance()
    {
        var instance = new TerminalInstanceViewModel(launcher, ui, logger)
        {
            WorkingDirectory = WorkingDirectory,
            FontFamily = FontFamily,
            FontSize = FontSize,
            Restart = Restart,
            Select = SelectTab,
            Close = CloseTab,
            OpenLink = OpenLink,
            Links = Links,
        };
        instance.Focused += OnInstanceFocused;
        return instance;
    }

    /// <summary>A view de um terminal ganhou o foco (copiar e colar valem para ele).</summary>
    public event Action<TerminalInstanceViewModel>? PaneFocused;

    private void OnInstanceFocused(TerminalInstanceViewModel instance)
    {
        PaneFocused?.Invoke(instance);
        if (TabOf(instance) is { } tab)
            Activate(tab, instance, focus: false);
    }

    private void Activate(TerminalTabViewModel tab, TerminalInstanceViewModel? instance, bool focus = true)
    {
        foreach (var other in Tabs)
        {
            other.IsActive = ReferenceEquals(other, tab);
            foreach (var pane in other.Panes)
                pane.IsActive = ReferenceEquals(pane, instance);
        }

        ActiveTab = tab;
        Active = instance;
        OnPropertyChanged(nameof(CanSplit));
        if (focus)
            instance?.RequestFocus();
    }

    partial void OnFontFamilyChanged(string value)
    {
        foreach (var pane in Tabs.SelectMany(tab => tab.Panes))
            pane.FontFamily = value;
    }

    partial void OnFontSizeChanged(double value)
    {
        foreach (var pane in Tabs.SelectMany(tab => tab.Panes))
            pane.FontSize = value;
    }
}