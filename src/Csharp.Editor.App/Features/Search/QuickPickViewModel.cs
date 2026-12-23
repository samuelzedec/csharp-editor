using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Language;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Roslyn;

namespace Csharp.Editor.App.Features.Search;

internal enum QuickPickMode
{
    Palette,
    Everywhere,
    RecentFiles,
}

internal enum QuickPickTab
{
    All,
    Files,
    Symbols,
    Actions,
}

internal enum QuickPickKind
{
    Action,
    File,
    Symbol,
}

internal sealed record QuickPickTabOption(QuickPickTab Tab, string Title)
{
    public override string ToString() => Title;
}

/// <summary>Um resultado: comando (<c>Value</c> = id), arquivo ou símbolo (<c>Value</c> = caminho).</summary>
internal sealed record QuickPickItem(QuickPickKind Kind, string Title, string? Detail, string? Hint, bool IsEnabled, string Value, TextPosition? Position = null, int Score = 0)
{
    public double Opacity => IsEnabled ? 1 : 0.45;

    public string KindText => Kind switch
    {
        QuickPickKind.Action => "Ação",
        QuickPickKind.File => "Arquivo",
        _ => "Símbolo",
    };
}

/// <summary>Fontes de dados da janela flutuante, para ela não depender do shell inteiro.</summary>
internal sealed record QuickPickSources(
    Func<SolutionTarget?> Target,
    Func<string?> ActiveFile,
    Func<string, CancellationToken, Task<Result<IReadOnlyList<SymbolMatch>>>> Symbols,
    Func<string, TextPosition?, Task> Open);

/// <summary>
/// Janela flutuante da command palette, do Search Everywhere (abas Tudo, Arquivos, Símbolos e Ações)
/// e dos arquivos recentes. Comandos executam pelo registro; símbolos vêm do servidor de linguagem,
/// com o pedido anterior cancelado a cada tecla.
/// </summary>
internal sealed partial class QuickPickViewModel : ObservableObject
{
    public const int MaxPerGroup = 15;
    public const int MaxResults = 200;

    private static readonly HashSet<string> Hidden = new(StringComparer.Ordinal)
    {
        CommandIds.TerminalSelect,
        CommandIds.TerminalOpenLink,
        CommandIds.TestsRunMarker,
        CommandIds.TestsOpenLocation,
        CommandIds.MarkdownSetMode,
        CommandIds.CommandsPalette,
        CommandIds.SideBarCancelDrag,
    };

    private readonly CommandRegistry _commands;
    private readonly KeymapProvider _keymaps;
    private readonly ISearchHistoryStore _store;
    private readonly IUiDispatcher _ui;
    private readonly QuickPickSources _sources;
    private readonly bool _isMacOS;
    private SearchHistory _history = SearchHistory.Empty;
    private readonly Task _historyLoaded;
    private IReadOnlyList<string> _files = [];
    private CancellationTokenSource? _symbolSearch;
    private int _generation;

    public QuickPickViewModel(CommandRegistry commands, KeymapProvider keymaps, ISearchHistoryStore store, IUiDispatcher ui, QuickPickSources sources, bool? isMacOS = null)
    {
        (_commands, _keymaps, _store, _ui, _sources) = (commands, keymaps, store, ui, sources);
        _isMacOS = isMacOS ?? OperatingSystem.IsMacOS();
        _historyLoaded = LoadHistoryAsync();
    }

    public IReadOnlyList<QuickPickTabOption> Tabs { get; } =
    [
        new(QuickPickTab.All, "Tudo"),
        new(QuickPickTab.Files, "Arquivos"),
        new(QuickPickTab.Symbols, "Símbolos"),
        new(QuickPickTab.Actions, "Ações"),
    ];

    /// <summary>Espera mínima entre teclas antes de pedir símbolos ao servidor.</summary>
    public TimeSpan SymbolDelay { get; init; } = TimeSpan.FromMilliseconds(150);

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial QuickPickMode Mode { get; private set; }

    public bool ShowTabs => Mode == QuickPickMode.Everywhere;

    public string Placeholder => Mode switch
    {
        QuickPickMode.Palette => "Digite o nome de uma ação",
        QuickPickMode.RecentFiles => "Arquivos recentes",
        _ => "Buscar arquivos, símbolos e ações",
    };

    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    [ObservableProperty]
    public partial QuickPickTabOption? SelectedTab { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<QuickPickItem> Items { get; private set; } = [];

    [ObservableProperty]
    public partial QuickPickItem? SelectedItem { get; set; }

    [ObservableProperty]
    public partial string? Status { get; private set; }

    /// <summary>Última busca de símbolos disparada (os testes aguardam por ela).</summary>
    public Task Searching { get; private set; } = Task.CompletedTask;

    public async Task OpenAsync(QuickPickMode mode, QuickPickTab tab = QuickPickTab.All)
    {
        await _historyLoaded;
        Mode = mode;
        OnPropertyChanged(nameof(ShowTabs));
        OnPropertyChanged(nameof(Placeholder));
        _files = mode != QuickPickMode.Palette && _sources.Target() is { } target
            ? await Task.Run(() => SolutionFileIndex.Build(target, CancellationToken.None))
            : [];
        Query = string.Empty;
        SelectedTab = Tabs.First(option => option.Tab == (mode == QuickPickMode.Everywhere ? tab : QuickPickTab.All));
        IsOpen = true;
        Refresh();
    }

    public void Close()
    {
        _symbolSearch?.Cancel();
        _generation++;
        IsOpen = false;
        Items = [];
        Status = null;
    }

    public void Move(int delta)
    {
        if (Items.Count == 0)
            return;

        var index = SelectedItem is { } selected ? IndexOf(selected) : -1;
        SelectedItem = Items[Math.Clamp(index + delta, 0, Items.Count - 1)];
    }

    public void MoveTab(int delta)
    {
        if (!ShowTabs || SelectedTab is not { } tab)
            return;

        SelectedTab = Tabs[(Tabs.ToList().IndexOf(tab) + delta + Tabs.Count) % Tabs.Count];
    }

    /// <summary>Executa o comando ou abre o arquivo/símbolo (o selecionado, sem <paramref name="item"/>).</summary>
    public async Task AcceptAsync(QuickPickItem? item = null)
    {
        if ((item ?? SelectedItem) is not { IsEnabled: true } chosen)
            return;

        Close();
        if (chosen.Kind == QuickPickKind.Action)
        {
            _history = _history.WithCommand(chosen.Value);
            _ = _store.SaveAsync(_history, CancellationToken.None);
            await _commands.ExecuteAsync(chosen.Value);
            return;
        }

        await _sources.Open(chosen.Value, chosen.Position);
    }

    /// <summary>Guarda o arquivo como o mais recente da solução atual.</summary>
    public void RecordFile(string path)
    {
        if (_sources.Target() is not { } target)
            return;

        _history = _history.WithFile(SolutionKey(target), Path.GetFullPath(path));
        _ = _store.SaveAsync(_history, CancellationToken.None);
    }

    partial void OnQueryChanged(string value)
    {
        if (IsOpen)
            Refresh();
    }

    partial void OnSelectedTabChanged(QuickPickTabOption? value)
    {
        if (IsOpen)
            Refresh();
    }

    private async Task LoadHistoryAsync() => _history = await _store.LoadAsync(CancellationToken.None);

    private int IndexOf(QuickPickItem item)
    {
        for (var index = 0; index < Items.Count; index++)
        {
            if (ReferenceEquals(Items[index], item))
                return index;
        }

        return -1;
    }

    private void Refresh()
    {
        _symbolSearch?.Cancel();
        var generation = ++_generation;
        var query = Query.Trim();
        var tab = SelectedTab?.Tab ?? QuickPickTab.All;
        var items = Mode switch
        {
            QuickPickMode.Palette => Actions(query, MaxResults),
            QuickPickMode.RecentFiles => RecentFiles(query),
            _ => tab switch
            {
                QuickPickTab.Files => Files(query, MaxResults),
                QuickPickTab.Actions => Actions(query, MaxResults),
                QuickPickTab.Symbols => [],
                _ => [.. Files(query, MaxPerGroup), .. Actions(query, MaxPerGroup)],
            },
        };

        Show(items);
        var wantsSymbols = Mode == QuickPickMode.Everywhere && tab is QuickPickTab.All or QuickPickTab.Symbols;
        if (!wantsSymbols)
            return;

        if (query.Length < 2)
        {
            Status = tab == QuickPickTab.Symbols ? "Digite ao menos duas letras para buscar símbolos." : Status;
            return;
        }

        var search = _symbolSearch = new CancellationTokenSource();
        Status = "Buscando símbolos…";
        Searching = SearchSymbolsAsync(query, tab, items, generation, search.Token);
    }

    private async Task SearchSymbolsAsync(string query, QuickPickTab tab, IReadOnlyList<QuickPickItem> current, int generation, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(SymbolDelay, cancellationToken);
            var result = await _sources.Symbols(query, cancellationToken);
            var symbols = result.IsSuccess ? Symbols(query, result.Value, tab == QuickPickTab.All ? MaxPerGroup : MaxResults) : [];
            _ui.Post(() =>
            {
                if (generation != _generation)
                    return;

                IReadOnlyList<QuickPickItem> merged = tab == QuickPickTab.All
                    ? [.. current.Where(item => item.Kind == QuickPickKind.File), .. symbols, .. current.Where(item => item.Kind == QuickPickKind.Action)]
                    : symbols;
                Show(merged);
                if (result.IsFailure)
                    Status = $"Símbolos indisponíveis: {result.Error.Message}";
            });
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Show(IReadOnlyList<QuickPickItem> items)
    {
        Items = items;
        SelectedItem = items.FirstOrDefault(item => item.IsEnabled) ?? items.FirstOrDefault();
        Status = items.Count == 0 && Query.Trim().Length > 0 ? "Nada encontrado." : null;
    }

    private List<QuickPickItem> Actions(string query, int limit)
    {
        var recent = _history.Commands.Select((id, index) => (id, index)).ToDictionary(pair => pair.id, pair => pair.index, StringComparer.Ordinal);
        var candidates = _commands.All
            .Where(command => !Hidden.Contains(command.Id) && !command.Id.StartsWith("quickPick.", StringComparison.Ordinal))
            .Select(command => (command, score: FuzzyMatch.Score(query, command.Title) ?? (FuzzyMatch.Score(query, command.Id) - 4)))
            .Where(pair => pair.score is not null)
            .Select(pair => new QuickPickItem(
                QuickPickKind.Action,
                pair.command.Title,
                pair.command.Id,
                _keymaps.Current?.GestureFor(pair.command.Id) is { } strokes ? KeyStroke.ToDisplayString(strokes, _isMacOS) : null,
                _commands.CanExecute(pair.command.Id),
                pair.command.Id,
                Score: pair.score!.Value + (recent.TryGetValue(pair.command.Id, out var index) ? 20 - index : 0)));

        return query.Length == 0
            ? [.. candidates
                .OrderBy(item => recent.TryGetValue(item.Value, out var index) ? index : int.MaxValue)
                .ThenBy(item => item.Title, StringComparer.CurrentCulture)
                .Take(limit)]
            : [.. candidates.OrderByDescending(item => item.Score).ThenBy(item => item.Title, StringComparer.CurrentCulture).Take(limit)];
    }

    private List<QuickPickItem> Files(string query, int limit)
    {
        var root = _sources.Target()?.RootDirectory;
        return [.. _files
            .Select(path => (path, score: FuzzyMatch.Score(query, Path.GetFileName(path)) ?? (FuzzyMatch.Score(query, Relative(root, path)) - 6)))
            .Where(pair => pair.score is not null)
            .OrderByDescending(pair => pair.score)
            .ThenBy(pair => pair.path.Length)
            .Take(limit)
            .Select(pair => File(pair.path, root, pair.score!.Value))];
    }

    private List<QuickPickItem> RecentFiles(string query)
    {
        if (_sources.Target() is not { } target)
            return [];

        var active = _sources.ActiveFile();
        var files = _history.FilesOf(SolutionKey(target)).Where(System.IO.File.Exists).ToList();
        if (active is not null && files.FindIndex(file => string.Equals(file, active, StringComparison.OrdinalIgnoreCase)) is >= 0 and var index)
        {
            files.Add(files[index]);
            files.RemoveAt(index);
        }

        return [.. files
            .Where(path => FuzzyMatch.Score(query, Path.GetFileName(path)) is not null || FuzzyMatch.Score(query, Relative(target.RootDirectory, path)) is not null)
            .Select(path => File(path, target.RootDirectory, 0))];
    }

    private static List<QuickPickItem> Symbols(string query, IReadOnlyList<SymbolMatch> symbols, int limit) =>
    [
        .. symbols
            .Where(symbol => !symbol.Location.IsMetadata)
            .Select(symbol => (symbol, path: symbol.Location.Uri.ToFilePath() is { IsSuccess: true } file ? file.Value : null))
            .Where(pair => pair.path is not null)
            .Select(pair => (pair.symbol, path: pair.path!))
            .Select(pair => new QuickPickItem(
                QuickPickKind.Symbol,
                pair.symbol.Name,
                pair.symbol.Container is null ? pair.symbol.Kind : $"{pair.symbol.Kind} · {pair.symbol.Container}",
                Path.GetFileName(pair.path),
                IsEnabled: true,
                pair.path,
                pair.symbol.Location.Range.Start,
                FuzzyMatch.Score(query, pair.symbol.Name) ?? 0))
            .OrderByDescending(item => item.Score)
            .Take(limit),
    ];

    private static QuickPickItem File(string path, string? root, int score) =>
        new(QuickPickKind.File, Path.GetFileName(path), Path.GetDirectoryName(Relative(root, path)), null, IsEnabled: true, path, Score: score);

    private static string Relative(string? root, string path) => root is null ? path : Path.GetRelativePath(root, path);

    private static string SolutionKey(SolutionTarget target) => Path.GetFullPath(target.SolutionPath ?? target.RootDirectory);
}