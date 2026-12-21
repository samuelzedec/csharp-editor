using System.Collections.ObjectModel;
using System.ComponentModel;

using CommunityToolkit.Mvvm.ComponentModel;

namespace Csharp.Editor.App.Features.Terminal;

/// <summary>Uma aba do painel: um terminal, ou dois lado a lado depois de dividir.</summary>
internal sealed partial class TerminalTabViewModel : ObservableObject
{
    public const int MaxPanes = 2;

    public TerminalTabViewModel(TerminalInstanceViewModel first) => Add(first);

    public ObservableCollection<TerminalInstanceViewModel> Panes { get; } = [];

    /// <summary>Nome dado pelo usuário; sem ele, o título do primeiro terminal (shell ou OSC).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    public partial string? CustomTitle { get; set; }

    [ObservableProperty]
    public partial bool IsActive { get; set; }

    [ObservableProperty]
    public partial bool IsRenaming { get; private set; }

    [ObservableProperty]
    public partial string RenameText { get; set; } = string.Empty;

    /// <summary>Botões da aba (selecionar e fechar), preenchidos pelo painel com os comandos do registro.</summary>
    [ObservableProperty]
    public partial System.Windows.Input.ICommand? Select { get; set; }

    [ObservableProperty]
    public partial System.Windows.Input.ICommand? Close { get; set; }

    public string Title => CustomTitle ?? (Panes.Count > 0 ? Panes[0].Title : "Terminal");

    public bool CanSplit => Panes.Count < MaxPanes;

    public void Add(TerminalInstanceViewModel pane)
    {
        Panes.Add(pane);
        if (Panes.Count == 1)
            pane.PropertyChanged += OnFirstPaneChanged;

        OnPropertyChanged(nameof(CanSplit));
    }

    public void Remove(TerminalInstanceViewModel pane)
    {
        var wasFirst = Panes.Count > 0 && ReferenceEquals(Panes[0], pane);
        Panes.Remove(pane);
        if (wasFirst)
        {
            pane.PropertyChanged -= OnFirstPaneChanged;
            if (Panes.Count > 0)
                Panes[0].PropertyChanged += OnFirstPaneChanged;
        }

        OnPropertyChanged(nameof(CanSplit));
        OnPropertyChanged(nameof(Title));
    }

    private void OnFirstPaneChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TerminalInstanceViewModel.Title))
            OnPropertyChanged(nameof(Title));
    }

    public void BeginRename()
    {
        RenameText = Title;
        IsRenaming = true;
    }

    /// <summary>Nome vazio volta ao título automático.</summary>
    public void ConfirmRename()
    {
        if (!IsRenaming)
            return;

        CustomTitle = string.IsNullOrWhiteSpace(RenameText) ? null : RenameText.Trim();
        IsRenaming = false;
    }

    public void CancelRename() => IsRenaming = false;
}