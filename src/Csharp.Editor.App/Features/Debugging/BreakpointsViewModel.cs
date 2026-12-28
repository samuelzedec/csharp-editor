using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Debugging.Debugging;

namespace Csharp.Editor.App.Features.Debugging;

/// <summary>Arquivo e linha (base 1) onde alternar um breakpoint: clique na margem do editor.</summary>
internal sealed record BreakpointLocation(string FilePath, int Line);

/// <summary>
/// Os breakpoints da solução aberta (Fase 1E, E3). Prende cada um ao texto das abas abertas, avisa quando os
/// de um arquivo mudam (a margem redesenha e a sessão de depuração reenvia) e grava por solução no
/// diretório de dados do usuário, com espera. Tudo na UI thread.
/// </summary>
internal sealed class BreakpointsViewModel
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    private readonly IBreakpointStore _store;
    private readonly EditorWorkspaceViewModel _editor;
    private readonly TimeSpan _saveDelay;
    private readonly Dictionary<EditorDocumentViewModel, AvaloniaEdit.Document.TextDocument> _tracked = [];
    private SavedBreakpoints _saved = SavedBreakpoints.Empty;
    private string? _solution;
    private CancellationTokenSource? _pendingSave;

    public BreakpointsViewModel(IBreakpointStore store, EditorWorkspaceViewModel editor, TimeSpan? saveDelay = null)
    {
        (_store, _editor) = (store, editor);
        _saveDelay = saveDelay ?? TimeSpan.FromMilliseconds(300);
        editor.Tabs.CollectionChanged += OnTabsChanged;
    }

    public ObservableCollection<Breakpoint> All { get; } = [];

    /// <summary>Os breakpoints do arquivo mudaram: criado, removido, condição ou habilitado.</summary>
    public event Action<string>? FileChanged;

    /// <summary>Última gravação agendada (os testes aguardam por ela).</summary>
    public Task Saving { get; private set; } = Task.CompletedTask;

    public static bool SamePath(string left, string right) => PathComparer.Equals(left, right);

    public IReadOnlyList<Breakpoint> In(string filePath) => [.. All.Where(breakpoint => SamePath(breakpoint.FilePath, filePath))];

    public Breakpoint? At(string filePath, int line) => All.FirstOrDefault(breakpoint => breakpoint.Line == line && SamePath(breakpoint.FilePath, filePath));

    /// <summary>Breakpoints habilitados por arquivo, para começar uma sessão.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<BreakpointRequest>> Requests() =>
        All.Where(breakpoint => breakpoint.IsEnabled)
            .GroupBy(breakpoint => breakpoint.FilePath, PathComparer)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<BreakpointRequest>)[.. group.Select(breakpoint => breakpoint.ToRequest())], PathComparer);

    /// <summary>Breakpoints habilitados de um arquivo (lista vazia tira todos dele no debugger).</summary>
    public IReadOnlyList<BreakpointRequest> RequestsFor(string filePath) =>
        [.. In(filePath).Where(breakpoint => breakpoint.IsEnabled).Select(breakpoint => breakpoint.ToRequest())];

    /// <summary>Cria o breakpoint na linha ou tira o que já está lá.</summary>
    public void Toggle(string filePath, int line)
    {
        if (At(filePath, line) is { } existing)
        {
            Remove(existing);
            return;
        }

        var breakpoint = new Breakpoint(filePath, line);
        if (_editor.Tabs.FirstOrDefault(tab => SamePath(tab.FilePath, filePath)) is { } open)
            breakpoint.Attach(open.Document);

        Add(breakpoint);
        Changed(filePath);
    }

    public void Remove(Breakpoint breakpoint)
    {
        if (!All.Remove(breakpoint))
            return;

        breakpoint.PropertyChanged -= OnBreakpointChanged;
        Changed(breakpoint.FilePath);
    }

    public void RemoveAll()
    {
        var files = All.Select(breakpoint => breakpoint.FilePath).Distinct(PathComparer).ToList();
        foreach (var breakpoint in All)
            breakpoint.PropertyChanged -= OnBreakpointChanged;

        All.Clear();
        foreach (var file in files)
            Changed(file);
    }

    /// <summary>O debugger respondeu ao <c>setBreakpoints</c> de um arquivo, na ordem pedida.</summary>
    public void ApplyStatus(string filePath, IReadOnlyList<BreakpointState> states)
    {
        var enabled = In(filePath).Where(breakpoint => breakpoint.IsEnabled).ToList();
        for (var index = 0; index < enabled.Count && index < states.Count; index++)
        {
            enabled[index].Status = states[index].Verified ? BreakpointStatus.Verified : BreakpointStatus.Unverified;
            enabled[index].Message = states[index].Message;
        }
    }

    /// <summary>A sessão acabou: o estado de cada breakpoint volta a ser desconhecido.</summary>
    public void ResetStatus()
    {
        foreach (var breakpoint in All)
            (breakpoint.Status, breakpoint.Message) = (BreakpointStatus.Unknown, null);
    }

    /// <summary>Abre os breakpoints salvos da solução.</summary>
    public async Task LoadAsync(string solution)
    {
        Clear();
        _solution = solution;
        _saved = await _store.LoadAsync(CancellationToken.None);
        if (_solution != solution)
            return;

        foreach (var saved in _saved.Of(solution))
        {
            var breakpoint = new Breakpoint(saved.File, saved.Line, saved.Condition, saved.Enabled);
            if (_editor.Tabs.FirstOrDefault(tab => SamePath(tab.FilePath, saved.File)) is { } open)
                breakpoint.Attach(open.Document);

            Add(breakpoint);
        }

        foreach (var file in All.Select(breakpoint => breakpoint.FilePath).Distinct(PathComparer))
            FileChanged?.Invoke(file);
    }

    /// <summary>Fecha a solução: grava as linhas atuais e esvazia a lista.</summary>
    public async Task CloseAsync()
    {
        if (_solution is not null)
        {
            _pendingSave?.Cancel();
            await SaveNowAsync();
        }

        Clear();
        _solution = null;
    }

    private void Clear()
    {
        var files = All.Select(breakpoint => breakpoint.FilePath).Distinct(PathComparer).ToList();
        foreach (var breakpoint in All)
            breakpoint.PropertyChanged -= OnBreakpointChanged;

        All.Clear();
        foreach (var file in files)
            FileChanged?.Invoke(file);
    }

    private void Add(Breakpoint breakpoint)
    {
        breakpoint.PropertyChanged += OnBreakpointChanged;
        var index = 0;
        while (index < All.Count && Compare(All[index], breakpoint) <= 0)
            index++;

        All.Insert(index, breakpoint);
    }

    private static int Compare(Breakpoint left, Breakpoint right)
    {
        var byFile = string.Compare(left.FilePath, right.FilePath, StringComparison.OrdinalIgnoreCase);
        return byFile != 0 ? byFile : left.Line.CompareTo(right.Line);
    }

    private void OnBreakpointChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is Breakpoint breakpoint && e.PropertyName is nameof(Breakpoint.Condition) or nameof(Breakpoint.IsEnabled))
            Changed(breakpoint.FilePath);
    }

    private void Changed(string filePath)
    {
        FileChanged?.Invoke(filePath);
        ScheduleSave();
    }

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var tab in _tracked.Keys.Where(tab => !_editor.Tabs.Contains(tab)).ToList())
            Untrack(tab);

        foreach (var tab in _editor.Tabs.Where(tab => !_tracked.ContainsKey(tab)))
            Track(tab);
    }

    private void Track(EditorDocumentViewModel tab)
    {
        _tracked[tab] = tab.Document;
        tab.Document.Changed += OnDocumentChanged;
        foreach (var breakpoint in In(tab.FilePath))
            breakpoint.Attach(tab.Document);
    }

    private void Untrack(EditorDocumentViewModel tab)
    {
        if (!_tracked.Remove(tab, out var document))
            return;

        document.Changed -= OnDocumentChanged;
        var breakpoints = In(tab.FilePath);
        foreach (var breakpoint in breakpoints)
            breakpoint.Detach();

        if (breakpoints.Count > 0)
            ScheduleSave();
    }

    /// <summary>Uma edição pode mover linhas ou apagar a linha de um breakpoint (que então sai da lista).</summary>
    private void OnDocumentChanged(object? sender, AvaloniaEdit.Document.DocumentChangeEventArgs e)
    {
        if (_tracked.FirstOrDefault(pair => ReferenceEquals(pair.Value, sender)).Key is not { } tab)
            return;

        var breakpoints = In(tab.FilePath);
        var deleted = breakpoints.Where(breakpoint => breakpoint.IsDeleted).ToList();
        foreach (var breakpoint in breakpoints.Except(deleted))
            breakpoint.RefreshLine();

        foreach (var breakpoint in deleted)
            Remove(breakpoint);
    }

    private void ScheduleSave()
    {
        if (_solution is null)
            return;

        _pendingSave?.Cancel();
        _pendingSave = new CancellationTokenSource();
        Saving = SaveLaterAsync(_pendingSave.Token);
    }

    private async Task SaveLaterAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (_saveDelay > TimeSpan.Zero)
                await Task.Delay(_saveDelay, cancellationToken);

            await SaveNowAsync();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private Task SaveNowAsync()
    {
        if (_solution is null)
            return Task.CompletedTask;

        _saved = _saved.With(_solution, [.. All.Select(breakpoint => new SavedBreakpoint(breakpoint.FilePath, breakpoint.Line, breakpoint.Condition, breakpoint.IsEnabled))]);
        return _store.SaveAsync(_saved, CancellationToken.None);
    }
}