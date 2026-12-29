using System.Collections.ObjectModel;
using System.Windows.Input;

using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Testing;
using Csharp.Editor.Protocol.Roslyn;
using Csharp.Editor.Testing.Session;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.App.Features.Tests;

/// <summary>
/// Painel Testes (Fase 1B, E3): árvore com estado, busca e filtros, detalhe do teste selecionado e as
/// ações de execução. Vive na UI thread; a sessão roda em fundo e os eventos dela entram por
/// <see cref="IUiDispatcher.Post"/>. A descoberta (que compila) só começa quando o painel abre.
/// </summary>
internal sealed partial class TestsPanelViewModel : ObservableObject
{
    public const string AllTraits = "Todos os traits";

    /// <summary>Acima disso a lista é trocada de uma vez, em vez de item a item.</summary>
    private const int ReplaceThreshold = 200;

    private readonly ITestSession _session;
    private readonly IUiDispatcher _ui;
    private readonly ILogger _logger;
    private readonly Dictionary<string, TestCaseResult> _results = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TestRow> _rowsByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _expansion = new(StringComparer.Ordinal);
    private IReadOnlyList<TestNode> _trees = [];
    private IReadOnlyList<TestRow> _selection = [];
    private SolutionTarget? _target;
    private volatile bool _loaded;
    private int _generation;
    private TestSessionStatus _status = new(TestSessionActivity.Idle);
    private string? _operationError;
    private LastRun? _lastRun;

    public TestsPanelViewModel(ITestSession session, IUiDispatcher ui, ILogger<TestsPanelViewModel>? logger = null)
    {
        (_session, _ui) = (session, ui);
        _logger = logger ?? NullLogger<TestsPanelViewModel>.Instance;
        session.StatusChanged += status => _ui.Post(() => ApplyStatus(status));
        session.TestsChanged += () => _ui.Post(ApplyTests);
        session.ResultsReceived += batch => _ui.Post(() => ApplyResults(batch));
        session.BuildFinished += diagnostics => _ui.Post(() => BuildFinished?.Invoke(diagnostics));
    }

    /// <summary>Linhas visíveis da árvore (já filtradas e respeitando o que está recolhido).</summary>
    [ObservableProperty]
    public partial ObservableCollection<TestRow> Rows { get; private set; } = [];

    /// <summary>Linha principal da seleção: é ela que o detalhe mostra.</summary>
    [ObservableProperty]
    public partial TestRow? SelectedRow { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ShowPassed { get; set; }

    [ObservableProperty]
    public partial bool ShowFailed { get; set; }

    [ObservableProperty]
    public partial bool ShowSkipped { get; set; }

    [ObservableProperty]
    public partial bool ShowNotRun { get; set; }

    /// <summary>Pares <c>Nome=Valor</c> dos testes descobertos, depois de <see cref="AllTraits"/>.</summary>
    public ObservableCollection<string> TraitOptions { get; } = [AllTraits];

    [ObservableProperty]
    public partial string? SelectedTrait { get; set; } = AllTraits;

    /// <summary>Dicas dos botões da barra, com o atalho efetivo do keymap (preenchidas pelo shell).</summary>
    [ObservableProperty]
    public partial string RunAllTip { get; set; } = "Executar todos";

    [ObservableProperty]
    public partial string RunSelectedTip { get; set; } = "Executar selecionados";

    [ObservableProperty]
    public partial string DebugSelectedTip { get; set; } = "Depurar selecionados";

    [ObservableProperty]
    public partial string RunFailedTip { get; set; } = "Executar os que falharam";

    [ObservableProperty]
    public partial string RerunLastTip { get; set; } = "Repetir última execução";

    [ObservableProperty]
    public partial string CancelTip { get; set; } = "Cancelar";

    /// <summary>O que a sessão está fazendo, ou o resumo dos testes quando ela está parada.</summary>
    [ObservableProperty]
    public partial string StatusText { get; private set; } = string.Empty;

    /// <summary>Erros da última operação e projetos que não puderam ser descobertos.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    [ObservableProperty]
    public partial TestDetail? Detail { get; private set; }

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    public ICommand? RunAllCommand { get; set; }
    public ICommand? RunSelectedCommand { get; set; }

    public ICommand? DebugSelectedCommand { get; set; }

    /// <summary>Quem inicia o processo de teste sob o debugger (o painel Depurar); sem ele, não há depurar.</summary>
    public ITestHostLauncher? Debugger { get; set; }
    public ICommand? RunFailedCommand { get; set; }
    public ICommand? RerunLastCommand { get; set; }
    public ICommand? CancelCommand { get; set; }
    public ICommand? OpenFrameCommand { get; set; }

    /// <summary>A disponibilidade das ações mudou (ocupado, seleção, falhas).</summary>
    public event Action? AvailabilityChanged;

    /// <summary>Árvore ou resultados mudaram (a margem do editor recalcula o estado dos marcadores).</summary>
    public event Action? StateChanged;

    /// <summary>Pedido de abrir um arquivo na linha (a partir de 1).</summary>
    public event Action<string, int>? NavigateRequested;

    /// <summary>O build antes de descobrir ou executar terminou: erros e avisos para o painel Problemas (UI thread).</summary>
    public event Action<IReadOnlyList<Csharp.Editor.Core.Diagnostics.EditorDiagnostic>>? BuildFinished;

    /// <summary>Operação em andamento (os testes aguardam por ela).</summary>
    public Task Operation { get; private set; } = Task.CompletedTask;

    public bool CanRun => _target is not null && !IsBusy;
    public bool CanRunSelected => CanRun && SelectedTestIds().Count > 0;
    public bool CanRunFailed => CanRun && _results.Values.Any(result => result.Outcome == TestOutcome.Failed);
    public bool CanRerunLast => CanRun && _lastRun is not null;
    public bool CanCancel => IsBusy;

    /// <summary>Solução aberta (ou nenhuma). Trocar de solução descarta árvore e resultados.</summary>
    public void SetTarget(SolutionTarget? target)
    {
        if (IsBusy)
            _session.Cancel();

        _generation++;
        _target = target;
        _loaded = false;
        _lastRun = null;
        _operationError = null;
        _trees = [];
        _results.Clear();
        _rowsByKey.Clear();
        _expansion.Clear();
        _selection = [];
        SelectedRow = null;
        Rows = [];
        ResetTraits([]);
        StateChanged?.Invoke();
        IsBusy = false;
        _status = new TestSessionStatus(TestSessionActivity.Idle);
        UpdateStatus();
        AvailabilityChanged?.Invoke();
    }

    /// <summary>Descobre os testes na primeira vez que o painel abre (ou depois de trocar de solução).</summary>
    public Task EnsureLoadedAsync() =>
        _target is null || _loaded || IsBusy ? Task.CompletedTask : StartAsync(null, (_, token) => LoadCoreAsync(token));

    public Task RunAllAsync() => StartAsync(LastRun.All, (_, token) => _session.RunAllAsync(token));

    public Task RunSelectedAsync()
    {
        var ids = SelectedTestIds();
        return ids.Count == 0 ? Task.CompletedTask : StartAsync(new LastRun(ids), (_, token) => _session.RunAsync(ids, token));
    }

    /// <summary>Depura os testes selecionados (de um projeto MTP; o processo abre no painel Depurar).</summary>
    public Task DebugSelectedAsync()
    {
        var ids = SelectedTestIds();
        return ids.Count == 0 || Debugger is not { } debugger
            ? Task.CompletedTask
            : StartAsync(null, (_, token) => _session.DebugAsync(ids, debugger, token), isRun: true);
    }

    /// <summary>Depura os testes de um marcador da margem, como <see cref="RunMarkerAsync"/>.</summary>
    public Task DebugMarkerAsync(TestMarker marker) =>
        Debugger is not { } debugger
            ? Task.CompletedTask
            : StartAsync(null, async (session, token) =>
            {
                List<string> ids = [.. session.Trees.SelectMany(tree => tree.Tests()).Where(marker.Matches).Select(test => test.Id)];
                if (ids.Count == 0)
                    return Error.NotFound($"O runner não encontrou testes para {marker.DisplayName}.");

                return await session.DebugAsync(ids, debugger, token);
            }, isRun: true);

    public Task RunFailedAsync()
    {
        List<string> failed = [.. _results.Values.Where(result => result.Outcome == TestOutcome.Failed).Select(result => result.TestId)];
        return failed.Count == 0 ? Task.CompletedTask : StartAsync(new LastRun(failed), (_, token) => _session.RunAsync(failed, token));
    }

    public Task RerunLastAsync() => _lastRun switch
    {
        null => Task.CompletedTask,
        { TestIds: null } => RunAllAsync(),
        { TestIds: { } ids } => StartAsync(_lastRun, (_, token) => _session.RunAsync(ids, token)),
    };

    public void Cancel() => _session.Cancel();

    /// <summary>
    /// Executa os testes de um marcador da margem. Antes da primeira descoberta não há ids: a operação
    /// descobre primeiro e só então procura os testes do marcador na árvore.
    /// </summary>
    public Task RunMarkerAsync(TestMarker marker) =>
        StartAsync(null, async (session, token) =>
        {
            List<string> ids = [.. session.Trees.SelectMany(tree => tree.Tests()).Where(marker.Matches).Select(test => test.Id)];
            if (ids.Count == 0)
                return Error.NotFound($"O runner não encontrou testes para {marker.DisplayName}.");

            _lastRun = new LastRun(ids);
            return await session.RunAsync(ids, token);
        }, isRun: true);

    /// <summary>Estado agregado dos testes do marcador; sem testes conhecidos, não executado.</summary>
    public TestOutcome OutcomeOf(TestMarker marker)
    {
        TestTally total = default;
        foreach (var test in _trees.SelectMany(tree => tree.Tests()).Where(marker.Matches))
        {
            var result = _results.GetValueOrDefault(test.Id);
            total += TestTally.Of(result?.Outcome ?? TestOutcome.NotRun, result?.Duration);
        }

        return total.Outcome;
    }

    /// <summary>Ao sair: cancela o que estiver rodando, espera um pouco o fim e libera a sessão.</summary>
    public async Task ShutdownAsync()
    {
        _session.Cancel();
        await Task.WhenAny(Operation, Task.Delay(TimeSpan.FromSeconds(5)));
        if (Operation.IsCompleted)
            _session.Dispose();
    }

    /// <summary>Seleção da lista (pode ter várias linhas); a última vira a principal.</summary>
    public void SetSelection(IReadOnlyList<TestRow> rows)
    {
        _selection = rows;
        AvailabilityChanged?.Invoke();
    }

    /// <summary>Recolhe ou expande um nó com filhos.</summary>
    public void Toggle(TestRow row)
    {
        if (!row.HasChildren)
            return;

        _expansion[row.Key] = !row.IsExpanded;
        Rebuild();
    }

    public void OpenFrame(StackFrameLine frame)
    {
        if (frame.FilePath is { } path)
            NavigateRequested?.Invoke(path, frame.Line);
    }

    /// <summary>Ids dos testes abaixo das linhas selecionadas, sem repetição.</summary>
    public IReadOnlyList<string> SelectedTestIds()
    {
        IEnumerable<TestRow> rows = _selection.Count > 0 ? _selection : SelectedRow is { } row ? [row] : [];
        return [.. rows.SelectMany(row => row.Node.Tests()).Select(test => test.Id).Distinct(StringComparer.Ordinal)];
    }

    partial void OnSelectedRowChanged(TestRow? value)
    {
        UpdateDetail();
        AvailabilityChanged?.Invoke();
    }

    partial void OnSearchTextChanged(string value) => Rebuild();

    partial void OnShowPassedChanged(bool value) => Rebuild();

    partial void OnShowFailedChanged(bool value) => Rebuild();

    partial void OnShowSkippedChanged(bool value) => Rebuild();

    partial void OnShowNotRunChanged(bool value) => Rebuild();

    partial void OnSelectedTraitChanged(string? value) => Rebuild();

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanRun));
        AvailabilityChanged?.Invoke();
    }

    private Task StartAsync(LastRun? run, Func<ITestSession, CancellationToken, Task<Result>> operation, bool isRun = false)
    {
        if (_target is null || IsBusy)
            return Task.CompletedTask;

        if (run is not null)
            _lastRun = run;

        IsBusy = true;
        _operationError = null;
        UpdateNotice();
        return Operation = RunOperationAsync(_generation, isRun || run is not null, operation);
    }

    private async Task RunOperationAsync(int generation, bool isRun, Func<ITestSession, CancellationToken, Task<Result>> operation)
    {
        Result result;
        try
        {
            result = await Task.Run(async () =>
            {
                if (isRun && !_loaded)
                {
                    var loaded = await LoadCoreAsync(CancellationToken.None);
                    if (loaded.IsFailure)
                        return loaded;
                }

                return await operation(_session, CancellationToken.None);
            });
        }
        catch (OperationCanceledException)
        {
            result = Result.Success();
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Falha inesperada na operação de testes");
            result = Error.Failure($"Falha inesperada: {exception.Message}");
        }

        if (generation != _generation)
            return;

        if (result.IsFailure && result.Error.Code != TestSession.BusyCode)
            _operationError = result.Error.Message;

        IsBusy = false;
        UpdateNotice();
        UpdateStatus();
    }

    /// <summary>Roda em fundo: compila e descobre. Os resultados antigos não valem mais para a árvore nova.</summary>
    private async Task<Result> LoadCoreAsync(CancellationToken cancellationToken)
    {
        var target = _target;
        if (target is null)
            return Result.Success();

        var result = await _session.LoadAsync(target.SolutionPath, target.ProjectPaths, cancellationToken);
        _loaded = result.IsSuccess;
        return result;
    }

    private void ApplyStatus(TestSessionStatus status)
    {
        _status = status;
        UpdateStatus();
    }

    private void ApplyTests()
    {
        if (_target is null)
            return;

        _trees = _session.Trees;
        var known = _trees.SelectMany(tree => tree.Tests()).Select(test => test.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var stale in _results.Keys.Where(id => !known.Contains(id)).ToList())
            _results.Remove(stale);

        ResetTraits(_trees.SelectMany(tree => tree.Tests()).SelectMany(test => test.Traits).Select(trait => $"{trait.Name}={trait.Value}"));
        Rebuild();
        UpdateNotice();
        UpdateStatus();
        StateChanged?.Invoke();
    }

    private void ApplyResults(IReadOnlyList<TestCaseResult> batch)
    {
        if (_target is null)
            return;

        foreach (var result in batch)
            _results[result.TestId] = result;

        if (IsStateFilterActive)
            Rebuild();
        else
            RefreshTallies();

        UpdateDetail();
        UpdateStatus();
        AvailabilityChanged?.Invoke();
        StateChanged?.Invoke();
    }

    private void ResetTraits(IEnumerable<string> traits)
    {
        var selected = SelectedTrait;
        List<string> options = [AllTraits, .. traits.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        if (options.SequenceEqual(TraitOptions))
            return;

        TraitOptions.Clear();
        foreach (var option in options)
            TraitOptions.Add(option);

        SelectedTrait = selected is not null && options.Contains(selected) ? selected : AllTraits;
    }

    private bool IsStateFilterActive => ShowPassed || ShowFailed || ShowSkipped || ShowNotRun;

    private bool IsFilterActive => IsStateFilterActive || SearchText.Trim().Length > 0 || SelectedTrait is not (null or AllTraits);

    private bool Matches(DiscoveredTest test, TestOutcome outcome)
    {
        var search = SearchText.Trim();
        if (search.Length > 0
            && !test.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase)
            && !test.FullyQualifiedName.Contains(search, StringComparison.OrdinalIgnoreCase))
            return false;

        if (SelectedTrait is { } trait and not AllTraits && !test.Traits.Any(item => $"{item.Name}={item.Value}" == trait))
            return false;

        if (!IsStateFilterActive)
            return true;

        return outcome switch
        {
            TestOutcome.Passed => ShowPassed,
            TestOutcome.Failed => ShowFailed,
            TestOutcome.Skipped => ShowSkipped,
            _ => ShowNotRun,
        };
    }

    private bool IsExpanded(TestNode node) =>
        _expansion.TryGetValue(node.Key, out var expanded) ? expanded : node.Kind != TestNodeKind.Method;

    /// <summary>Monta as linhas visíveis de novo e sincroniza a lista mexendo só no trecho que mudou.</summary>
    private void Rebuild()
    {
        List<TestRow> rows = [];
        HashSet<string> used = new(StringComparer.Ordinal);
        var forceExpand = IsFilterActive;
        foreach (var tree in _trees)
            Visit(tree, 0, visible: true);

        foreach (var stale in _rowsByKey.Keys.Where(key => !used.Contains(key)).ToList())
            _rowsByKey.Remove(stale);

        Sync(rows);
        if (SelectedRow is { } selected && !used.Contains(selected.Key))
            SelectedRow = null;

        _selection = [.. _selection.Where(row => used.Contains(row.Key))];
        UpdateDetail();
        AvailabilityChanged?.Invoke();

        TestTally Visit(TestNode node, int depth, bool visible)
        {
            if (node.Children.Count == 0)
            {
                if (node.Test is not { } test)
                    return default;

                var result = _results.GetValueOrDefault(test.Id);
                var outcome = result?.Outcome ?? TestOutcome.NotRun;
                if (!Matches(test, outcome))
                    return default;

                var tally = TestTally.Of(outcome, result?.Duration);
                if (visible)
                    rows.Add(RowFor(node, depth, tally));

                return tally;
            }

            var index = rows.Count;
            var expanded = forceExpand || IsExpanded(node);
            TestTally total = default;
            foreach (var child in node.Children)
                total += Visit(child, depth + 1, visible && expanded);

            if (total.Total == 0)
                return total;

            if (visible)
            {
                var row = RowFor(node, depth, total);
                row.IsExpanded = expanded;
                rows.Insert(index, row);
            }

            return total;
        }

        TestRow RowFor(TestNode node, int depth, TestTally tally)
        {
            if (!_rowsByKey.TryGetValue(node.Key, out var row) || row.Depth != depth)
                _rowsByKey[node.Key] = row = new TestRow(node, depth);

            used.Add(node.Key);
            row.Update(node, tally);
            return row;
        }
    }

    /// <summary>Só os estados mudaram: recalcula contagens e ícones nas linhas que já estão na lista.</summary>
    private void RefreshTallies()
    {
        foreach (var tree in _trees)
            Tally(tree);

        TestTally Tally(TestNode node)
        {
            TestTally total;
            if (node.Children.Count == 0)
            {
                if (node.Test is not { } test || !Matches(test, TestOutcome.NotRun))
                    return default;

                var result = _results.GetValueOrDefault(test.Id);
                total = TestTally.Of(result?.Outcome ?? TestOutcome.NotRun, result?.Duration);
            }
            else
            {
                total = default;
                foreach (var child in node.Children)
                    total += Tally(child);
            }

            if (total.Total > 0 && _rowsByKey.TryGetValue(node.Key, out var row))
                row.Update(node, total);

            return total;
        }
    }

    private void Sync(List<TestRow> rows)
    {
        var current = Rows;
        var prefix = 0;
        while (prefix < current.Count && prefix < rows.Count && ReferenceEquals(current[prefix], rows[prefix]))
            prefix++;

        var suffix = 0;
        while (suffix < current.Count - prefix && suffix < rows.Count - prefix && ReferenceEquals(current[current.Count - 1 - suffix], rows[rows.Count - 1 - suffix]))
            suffix++;

        var removed = current.Count - prefix - suffix;
        var inserted = rows.Count - prefix - suffix;
        if (removed + inserted > ReplaceThreshold)
        {
            var selected = SelectedRow;
            Rows = new ObservableCollection<TestRow>(rows);
            if (selected is not null && rows.Contains(selected))
                SelectedRow = selected;

            return;
        }

        for (var i = 0; i < removed; i++)
            current.RemoveAt(prefix);

        for (var i = 0; i < inserted; i++)
            current.Insert(prefix + i, rows[prefix + i]);
    }

    private void UpdateDetail()
    {
        if (SelectedRow is not { } row)
        {
            Detail = null;
            return;
        }

        if (row.Node.Test is { } test && !row.HasChildren)
        {
            var result = _results.GetValueOrDefault(test.Id);
            var state = OutcomeText(result?.Outcome ?? TestOutcome.NotRun);
            if (result?.Duration is { } duration)
                state += $" em {TestTally.FormatDuration(duration)}";

            Detail = new TestDetail(test.DisplayName, state, result?.ErrorMessage, StackTraceParser.Parse(result?.StackTrace), result?.Output);
            return;
        }

        var summary = row.Tally.Summary();
        if (row.Tally.Duration is { } total)
            summary += $" · {TestTally.FormatDuration(total)}";

        Detail = new TestDetail(row.DisplayName, summary, null, [], null);
    }

    private void UpdateStatus()
    {
        StatusText = _status switch
        {
            { Activity: TestSessionActivity.Building, Build.CompletedProjects: > 0 and var count } => $"Compilando… ({count} {(count == 1 ? "projeto" : "projetos")})",
            { Activity: TestSessionActivity.Building } => "Compilando…",
            { Activity: TestSessionActivity.Discovering } => "Descobrindo testes…",
            { Activity: TestSessionActivity.Running } => "Executando testes…",
            _ when _target is null => string.Empty,
            _ when IsBusy && !_loaded => "Preparando…",
            _ when !_loaded => string.Empty,
            _ when _trees.Count == 0 => "Nenhum projeto de teste encontrado",
            _ => Summary(),
        };

        string Summary()
        {
            TestTally total = default;
            foreach (var test in _trees.SelectMany(tree => tree.Tests()))
            {
                var result = _results.GetValueOrDefault(test.Id);
                total += TestTally.Of(result?.Outcome ?? TestOutcome.NotRun, result?.Duration);
            }

            return total.Summary();
        }
    }

    private void UpdateNotice()
    {
        List<string> lines = [];
        if (_operationError is { } error)
            lines.Add(error);

        if (_loaded)
            lines.AddRange(_session.DiscoveryErrors.Select(item => item.Message).Where(message => !lines.Contains(message)));

        Notice = lines.Count == 0 ? null : string.Join('\n', lines);
    }

    private static string OutcomeText(TestOutcome outcome) => outcome switch
    {
        TestOutcome.Passed => "Passou",
        TestOutcome.Failed => "Falhou",
        TestOutcome.Skipped => "Ignorado",
        TestOutcome.Running => "Rodando",
        TestOutcome.Cancelled => "Cancelado",
        _ => "Não executado",
    };

    /// <summary>Última execução pedida: todos (<see langword="null"/>) ou estes ids.</summary>
    private sealed record LastRun(IReadOnlyList<string>? TestIds)
    {
        public static readonly LastRun All = new((IReadOnlyList<string>?)null);
    }
}