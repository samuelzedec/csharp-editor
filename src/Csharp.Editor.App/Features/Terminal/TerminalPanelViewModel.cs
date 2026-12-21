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

    public System.Windows.Input.ICommand? CloseTab { get; set; }

    [ObservableProperty]
    public partial System.Windows.Input.ICommand? NewCommand { get; set; }

    [ObservableProperty]
    public partial System.Windows.Input.ICommand? SplitCommand { get; set; }

    /// <summary>A última aba foi fechada: o painel deve sumir.</summary>
    public event Action? Emptied;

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
        var tab = new TerminalTabViewModel(instance) { Select = SelectTab, Close = CloseTab };
        Tabs.Add(tab);
        Activate(tab, instance);
        instance.Show();
        return instance;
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

    /// <summary>Fecha o terminal focado (só o shell dele); a aba some junto com o último terminal.</summary>
    public async Task CloseActiveAsync()
    {
        if (ActiveTab is not { } tab || Active is not { } instance)
            return;

        tab.Remove(instance);
        if (tab.Panes.Count == 0)
            RemoveTab(tab);
        else
            Activate(tab, tab.Panes[0]);

        await instance.CloseAsync();
    }

    /// <summary>Fecha a aba inteira (botão ×), com todos os shells dela.</summary>
    public async Task CloseTabAsync(TerminalTabViewModel tab)
    {
        if (!Tabs.Contains(tab))
            return;

        var panes = tab.Panes.ToList();
        RemoveTab(tab);
        foreach (var pane in panes)
            await pane.CloseAsync();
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

    public void BeginRename() => ActiveTab?.BeginRename();

    public bool IsRenaming => ActiveTab?.IsRenaming == true;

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
        };
        instance.Focused += OnInstanceFocused;
        return instance;
    }

    private void OnInstanceFocused(TerminalInstanceViewModel instance)
    {
        if (Tabs.FirstOrDefault(tab => tab.Panes.Contains(instance)) is { } tab)
            Activate(tab, instance, focus: false);
    }

    private void Activate(TerminalTabViewModel tab, TerminalInstanceViewModel? instance, bool focus = true)
    {
        foreach (var other in Tabs)
            other.IsActive = ReferenceEquals(other, tab);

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