using System.Collections.Specialized;

using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Language;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Lsp.Language;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.App.Features.Tests;

/// <summary>
/// Mantém os marcadores de teste das abas C#: pede as lentes de teste ao servidor ao abrir e depois de
/// editar (com espera), descarta respostas de versões velhas e atualiza o estado de cada marcador com os
/// resultados do painel Testes. Tudo na UI thread; só a espera e o pedido rodam fora dela.
/// </summary>
internal sealed partial class TestMarkersService
{
    private readonly EditorWorkspaceViewModel _editor;
    private readonly Func<DocumentUri, CancellationToken, Task<Result<IReadOnlyList<TestLens>>>> _lenses;
    private readonly TestsPanelViewModel _tests;
    private readonly IUiDispatcher _ui;
    private readonly TimeSpan _delay;
    private readonly ILogger _logger;
    private readonly Dictionary<EditorDocumentViewModel, CancellationTokenSource> _pending = [];

    public TestMarkersService(EditorWorkspaceViewModel editor, LanguageFeatures language, TestsPanelViewModel tests, IUiDispatcher ui, ILogger<TestMarkersService>? logger = null)
        : this(editor, language.TestLensesAsync, tests, ui, TimeSpan.FromMilliseconds(500), logger)
    {
    }

    internal TestMarkersService(
        EditorWorkspaceViewModel editor,
        Func<DocumentUri, CancellationToken, Task<Result<IReadOnlyList<TestLens>>>> lenses,
        TestsPanelViewModel tests,
        IUiDispatcher ui,
        TimeSpan delay,
        ILogger? logger = null)
    {
        (_editor, _lenses, _tests, _ui, _delay) = (editor, lenses, tests, ui, delay);
        _logger = logger ?? NullLogger.Instance;
        editor.Tabs.CollectionChanged += OnTabsChanged;
        tests.StateChanged += UpdateOutcomes;
        foreach (var tab in editor.Tabs)
            Track(tab);
    }

    /// <summary>Último pedido agendado (os testes aguardam por ele).</summary>
    public Task Pending { get; private set; } = Task.CompletedTask;

    /// <summary>Pede as lentes de novo em todas as abas (ex.: o servidor terminou de carregar os projetos).</summary>
    public void RefreshAll()
    {
        foreach (var tab in _editor.Tabs)
            Schedule(tab, immediate: true);
    }

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var tab in e.OldItems?.OfType<EditorDocumentViewModel>() ?? [])
            Untrack(tab);

        foreach (var tab in e.NewItems?.OfType<EditorDocumentViewModel>() ?? [])
            Track(tab);

        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var tab in _pending.Keys.Where(tab => !_editor.Tabs.Contains(tab)).ToList())
                Untrack(tab);
        }
    }

    private void Track(EditorDocumentViewModel tab)
    {
        if (tab.LanguageId is null)
            return;

        tab.ChangesReady += OnChangesReady;
        Schedule(tab, immediate: true);
    }

    private void Untrack(EditorDocumentViewModel tab)
    {
        tab.ChangesReady -= OnChangesReady;
        if (_pending.Remove(tab, out var pending))
            pending.Cancel();
    }

    private void OnChangesReady(EditorDocumentViewModel tab, int version, IReadOnlyList<TextChange> changes) => Schedule(tab, immediate: false);

    private void Schedule(EditorDocumentViewModel tab, bool immediate)
    {
        if (tab.LanguageId is null)
            return;

        if (_pending.Remove(tab, out var previous))
            previous.Cancel();

        var cancellation = new CancellationTokenSource();
        _pending[tab] = cancellation;
        Pending = RefreshAsync(tab, tab.Version, immediate ? TimeSpan.Zero : _delay, cancellation.Token);
    }

    private async Task RefreshAsync(EditorDocumentViewModel tab, int version, TimeSpan delay, CancellationToken cancellationToken)
    {
        Result<IReadOnlyList<TestLens>> result;
        try
        {
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);

            result = await _lenses(tab.Uri, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (result.IsFailure)
        {
            LogLensesFailed(_logger, tab.FilePath, result.Error.Message);
            return;
        }

        var completion = new TaskCompletionSource();
        _ui.Post(() =>
        {
            if (!cancellationToken.IsCancellationRequested && tab.Version == version && _editor.Tabs.Contains(tab))
            {
                tab.TestMarkers = TestMarkerBuilder.Build(tab.Document, tab.FilePath, result.Value);
                UpdateOutcomes(tab);
            }

            completion.SetResult();
        });
        await completion.Task.ConfigureAwait(false);
    }

    private void UpdateOutcomes()
    {
        foreach (var tab in _editor.Tabs)
            UpdateOutcomes(tab);
    }

    private void UpdateOutcomes(EditorDocumentViewModel tab)
    {
        var changed = false;
        foreach (var marker in tab.TestMarkers)
        {
            var outcome = _tests.OutcomeOf(marker);
            changed |= marker.Outcome != outcome;
            marker.Outcome = outcome;
        }

        if (changed)
            tab.NotifyTestMarkersChanged();
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Lentes de teste de {Path} indisponíveis: {Reason}")]
    private static partial void LogLensesFailed(ILogger logger, string path, string reason);
}