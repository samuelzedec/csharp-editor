using System.Collections.ObjectModel;
using System.Windows.Input;

using CommunityToolkit.Mvvm.ComponentModel;

namespace Csharp.Editor.App.Features.Welcome;

/// <summary>
/// Tela inicial (estilo Rider): recentes com busca por nome, abrir, remover e abrir no terminal.
/// As ações passam pelo registro de comandos; aqui fica só o estado da lista.
/// </summary>
internal sealed partial class WelcomeViewModel(IRecentSolutionsStore store, TimeProvider? time = null) : ObservableObject
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private RecentSolutionList _list = RecentSolutionList.Empty;
    private IReadOnlyList<RecentItemViewModel> _all = [];

    public ObservableCollection<RecentItemViewModel> Items { get; } = [];

    /// <summary>Recentes persistidos, do mais novo para o mais antigo, sem o filtro da busca.</summary>
    public IReadOnlyList<RecentSolution> Recents => _list.Items;

    public ICommand? OpenSolution { get; set; }
    public ICommand? OpenFolder { get; set; }
    public ICommand? OpenTerminal { get; set; }
    public ICommand? OpenSettings { get; set; }
    public ICommand? OpenRecent { get; set; }
    public ICommand? RemoveRecent { get; set; }

    [ObservableProperty]
    public partial string? Notification { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial RecentItemViewModel? SelectedItem { get; set; }

    [ObservableProperty]
    public partial bool HasRecents { get; private set; }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        _list = await store.LoadAsync(cancellationToken);
        await RebuildAsync(cancellationToken);
    }

    public async Task RecordOpenedAsync(string path, string name, CancellationToken cancellationToken)
    {
        _list = _list.Touch(path, name, _time.GetUtcNow());
        await store.SaveAsync(_list, cancellationToken);
        await RebuildAsync(cancellationToken);
    }

    public async Task RemoveAsync(RecentItemViewModel item, CancellationToken cancellationToken)
    {
        _list = _list.Remove(item.Path);
        await store.SaveAsync(_list, cancellationToken);
        await RebuildAsync(cancellationToken);
    }

    /// <summary>Item que <c>Enter</c> abre: o selecionado, ou o primeiro da busca.</summary>
    public RecentItemViewModel? ItemToOpen => SelectedItem ?? Items.FirstOrDefault();

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    private async Task RebuildAsync(CancellationToken cancellationToken)
    {
        var items = _list.Items;
        _all = await Task.Run(() => items.Select(item => new RecentItemViewModel(item, File.Exists(item.Path) || Directory.Exists(item.Path))).ToList(), cancellationToken);
        HasRecents = _all.Count > 0;
        ApplyFilter();
        RecentsChanged?.Invoke();
    }

    /// <summary>A lista persistida mudou (abrir, fechar, remover); o menu Recentes se refaz.</summary>
    public event Action? RecentsChanged;

    private void ApplyFilter()
    {
        var query = SearchText.Trim();
        var selectedPath = SelectedItem?.Path;
        Items.Clear();
        foreach (var item in _all)
        {
            if (query.Length == 0 || item.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                Items.Add(item);
        }

        SelectedItem = Items.FirstOrDefault(item => item.Path == selectedPath);
    }
}