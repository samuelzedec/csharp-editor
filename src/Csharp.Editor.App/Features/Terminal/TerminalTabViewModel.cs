using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;

namespace Csharp.Editor.App.Features.Terminal;

/// <summary>
/// Uma aba do painel: um terminal, ou dois lado a lado depois de dividir. Na barra, cada terminal
/// tem o seu chip (com nome e ×) dentro do grupo da aba: fechar um mantém o outro.
/// </summary>
internal sealed partial class TerminalTabViewModel : ObservableObject
{
    public const int MaxPanes = 2;

    public TerminalTabViewModel(TerminalInstanceViewModel first) => Add(first);

    public ObservableCollection<TerminalInstanceViewModel> Panes { get; } = [];

    [ObservableProperty]
    public partial bool IsActive { get; set; }

    public bool CanSplit => Panes.Count < MaxPanes;

    public bool IsSplit => Panes.Count > 1;

    public void Add(TerminalInstanceViewModel pane)
    {
        Panes.Add(pane);
        NotifyLayout();
    }

    public void Remove(TerminalInstanceViewModel pane)
    {
        Panes.Remove(pane);
        NotifyLayout();
    }

    private void NotifyLayout()
    {
        OnPropertyChanged(nameof(CanSplit));
        OnPropertyChanged(nameof(IsSplit));
    }
}