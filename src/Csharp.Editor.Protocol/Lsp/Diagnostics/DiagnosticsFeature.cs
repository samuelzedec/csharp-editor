using System.Diagnostics;
using System.Text.Json;

using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.JsonRpc;
using Csharp.Editor.Protocol.Lsp.Client;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Lsp.Messages;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.Protocol.Lsp.Diagnostics;

/// <summary>
/// Diagnostics do servidor, juntando três fontes:
/// <list type="bullet">
/// <item><b>pull por documento</b> (<c>textDocument/diagnostic</c>) para cada provider registrado pelo
/// Roslyn (<c>syntax</c>, <c>DocumentCompilerSemantic</c>…), com debounce depois de cada mudança e
/// cancelamento (<c>$/cancelRequest</c>) do pull que ficou obsoleto;</item>
/// <item><b>pull de workspace</b> (<c>workspace/diagnostic</c>, provider <c>WorkspaceDocumentsAndProject</c>)
/// para os arquivos fechados, num laço com <c>previousResultIds</c>;</item>
/// <item><b>push</b> (<c>textDocument/publishDiagnostics</c>), aceito se o servidor mandar.</item>
/// </list>
/// </summary>
public sealed partial class DiagnosticsFeature : ICapabilityRegistrationHandler, ILanguageServerFeature, IAsyncDisposable
{
    /// <summary>Provider de workspace que cobre os documentos fechados e o projeto.</summary>
    public const string WorkspaceIdentifier = "WorkspaceDocumentsAndProject";

    /// <summary>Providers que não fazem sentido nesta fase (Edit and Continue, Hot Reload, XAML).</summary>
    private static readonly HashSet<string> IgnoredIdentifiers = new(StringComparer.Ordinal) { "enc", "HotReloadDiagnostics", "XamlDiagnostics" };

    private const string PushSource = "$push";
    private const string RestoreSource = "$restore";
    private const string WorkspaceSource = "$workspace";
    private const string WorkspaceToken = "workspace-diagnostics";
    private static readonly TimeSpan WorkspaceRetryDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan WorkspaceChangedDelay = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan MinimumSilence = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan RefreshPollInterval = TimeSpan.FromMilliseconds(50);

    private readonly Lock _gate = new();
    private readonly Dictionary<DocumentUri, Dictionary<string, IReadOnlyList<EditorDiagnostic>>> _bySource = [];
    private readonly Dictionary<(DocumentUri Uri, string Identifier), string> _documentResultIds = [];
    private readonly Dictionary<DocumentUri, string> _workspaceResultIds = [];
    private readonly Dictionary<DocumentUri, CancellationTokenSource> _pendingPulls = [];
    private readonly List<string> _documentIdentifiers = [];
    private readonly ILogger _logger;
    private readonly TimeSpan _debounce;
    private readonly DocumentSyncFeature _documents;
    private JsonRpcConnection? _connection;
    private CancellationTokenSource? _session;
    private CancellationTokenSource? _workspacePull;
    private Task _workspaceLoop = Task.CompletedTask;
    private bool _workspaceRegistered;
    private long? _workspacePullStart;
    private long _lastWorkspaceReport;
    private TimeSpan _longestWorkspacePull;
    private TaskCompletionSource _workspaceWake = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public DiagnosticsFeature(DocumentSyncFeature documents, ILogger<DiagnosticsFeature>? logger = null, TimeSpan? debounce = null)
    {
        _documents = documents;
        _logger = logger ?? NullLogger<DiagnosticsFeature>.Instance;
        _debounce = debounce ?? TimeSpan.FromMilliseconds(300);
        documents.DocumentSynced += OnDocumentSynced;
        documents.DocumentClosed += OnDocumentClosed;
    }

    /// <summary>
    /// Todos os diagnostics atuais de um documento (todas as fontes juntas, sem repetição). Disparado
    /// fora da UI thread.
    /// </summary>
    public event Action<DocumentUri, IReadOnlyList<EditorDiagnostic>>? DiagnosticsChanged;

    /// <summary>Instantâneo de todos os diagnostics conhecidos, por documento.</summary>
    public IReadOnlyDictionary<DocumentUri, IReadOnlyList<EditorDiagnostic>> Snapshot()
    {
        lock (_gate)
            return _bySource.ToDictionary(pair => pair.Key, pair => Merge(pair.Value));
    }

    /// <summary>
    /// Consulta tudo de novo e espera o resultado: abas abertas e, para os arquivos fechados, uma rodada
    /// de workspace sem novidade. <paramref name="settle"/> é o tempo para uma gravação em disco chegar ao
    /// servidor. Devolve <c>false</c> se <paramref name="limit"/> passar antes: o instantâneo pode estar
    /// desatualizado.
    /// </summary>
    /// <remarks>
    /// O Roslyn calcula no começo da rodada, manda os resultados parciais e segura a resposta até algo mudar.
    /// O protocolo não avisa quando o cálculo acaba: uma rodada em silêncio por mais tempo que a análise mais
    /// longa já vista conta como terminada. Antes do primeiro resultado não há referência, e nada conta.
    /// </remarks>
    public async Task<bool> RefreshAsync(TimeSpan settle, TimeSpan limit, CancellationToken cancellationToken)
    {
        var deadline = Stopwatch.GetTimestamp() + (long)(limit.TotalSeconds * Stopwatch.Frequency);
        await _documents.FlushAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        await Task.Delay(settle, cancellationToken).ConfigureAwait(false);
        var start = Stopwatch.GetTimestamp();
        RefreshOpenDocuments();
        while (Stopwatch.GetTimestamp() < deadline)
        {
            lock (_gate)
            {
                if (_pendingPulls.Count == 0 && IsWorkspaceSettled(start))
                    return true;

                _workspaceWake.TrySetResult();
            }

            await Task.Delay(RefreshPollInterval, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    /// <summary>Recebe os resultados parciais da rodada de workspace; outros tokens não são daqui.</summary>
    public void OnProgress(ProgressParams progress)
    {
        if (progress.Token.ValueKind != JsonValueKind.String || progress.Token.GetString() != WorkspaceToken || progress.Value.ValueKind != JsonValueKind.Object)
            return;

        lock (_gate)
        {
            _lastWorkspaceReport = Stopwatch.GetTimestamp();
            if (_workspacePullStart is { } start && Stopwatch.GetElapsedTime(start) is var elapsed && elapsed > _longestWorkspacePull)
                _longestWorkspacePull = elapsed;
        }

        ApplyWorkspaceReport(progress.Value.Deserialize(LspJsonContext.Default.WorkspaceDiagnosticReport));
    }

    private bool IsWorkspaceSettled(long since)
    {
        if (_workspacePullStart is not { } start || _longestWorkspacePull == TimeSpan.Zero)
            return false;

        var silence = _longestWorkspacePull > MinimumSilence ? _longestWorkspacePull : MinimumSilence;
        return Stopwatch.GetElapsedTime(Math.Max(Math.Max(start, since), _lastWorkspaceReport)) >= silence;
    }

    /// <summary>
    /// Recebe os <c>client/registerCapability</c>: cada <c>textDocument/diagnostic</c> registrado é um
    /// provider. Os com <c>workspaceDiagnostics</c> entram no pull de workspace; os outros, no pull por documento.
    /// </summary>
    /// <summary>Pulls de diagnostic não são desregistrados pelo Roslyn; nada a fazer.</summary>
    public void OnUnregistrations(UnregistrationParams unregistrations)
    {
    }

    public void OnRegistrations(RegistrationParams registrations)
    {
        foreach (var registration in registrations.Registrations)
        {
            if (registration.Method != LspMethods.Diagnostic || registration.RegisterOptions is not { ValueKind: JsonValueKind.Object } options)
                continue;

            if (options.TryGetProperty("documentSelector", out var selector) && selector.ValueKind == JsonValueKind.Array)
                continue;

            var identifier = options.TryGetProperty("identifier", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null;
            var workspace = options.TryGetProperty("workspaceDiagnostics", out var flag) && flag.ValueKind == JsonValueKind.True;
            if (identifier is null || IgnoredIdentifiers.Contains(identifier))
                continue;

            lock (_gate)
            {
                if (workspace)
                {
                    _workspaceRegistered |= identifier == WorkspaceIdentifier;
                }
                else if (!_documentIdentifiers.Contains(identifier))
                {
                    _documentIdentifiers.Add(identifier);
                }
            }

            LogProviderRegistered(_logger, identifier, workspace);
        }
    }

    /// <summary>
    /// Linha de log do servidor: erros de restore (<c>NU*</c>) só chegam assim e viram diagnostics do
    /// projeto; um "Restored" posterior limpa os do mesmo projeto.
    /// </summary>
    public void OnServerLog(string message)
    {
        switch (RestoreLogParser.Parse(message))
        {
            case RestoreLogEntry.Problem problem:
                IReadOnlyList<EditorDiagnostic> current;
                lock (_gate)
                    current = _bySource.TryGetValue(problem.Project, out var sources) && sources.TryGetValue(RestoreSource, out var list) ? list : [];

                if (!current.Contains(problem.Diagnostic))
                    Store(problem.Project, RestoreSource, [.. current, problem.Diagnostic]);
                break;

            case RestoreLogEntry.Restored restored:
                Store(restored.Project, RestoreSource, []);
                break;
        }
    }

    public void Configure(JsonRpcConnection connection)
    {
        connection.AddNotificationHandler(LspMethods.PublishDiagnostics, LspJsonContext.Default.PublishDiagnosticsParams, (parameters, _) =>
        {
            if (parameters is not null && ParseUri(parameters.Uri) is { } uri)
                Store(uri, PushSource, [.. parameters.Diagnostics.Select(diagnostic => diagnostic.ToEditorDiagnostic(uri))]);

            return ValueTask.CompletedTask;
        });

        connection.AddRequestHandler(LspMethods.DiagnosticRefresh, (_, _) =>
        {
            // O refresh vale para tudo: o long-poll do workspace em andamento pode nunca responder
            // (a mudança já aconteceu antes de ele abrir), então é cancelado e refeito na hora. Se o laço
            // estiver no intervalo entre rodadas, a próxima começa já.
            lock (_gate)
            {
                _workspacePull?.Cancel();
                _workspaceWake.TrySetResult();
            }

            RefreshOpenDocuments();
            return ValueTask.FromResult(RequestHandlerResult.Null);
        });
    }

    public Task OnSessionReadyAsync(JsonRpcConnection connection, CancellationToken cancellationToken)
    {
        var session = new CancellationTokenSource();
        lock (_gate)
        {
            _connection = connection;
            _session = session;
            _documentResultIds.Clear();
            _workspaceResultIds.Clear();
        }

        _workspaceLoop = Task.Run(() => RunWorkspaceLoopAsync(connection, session.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public void OnSessionEnded()
    {
        List<DocumentUri> cleared;
        lock (_gate)
        {
            _connection = null;
            _session?.Cancel();
            _session = null;
            foreach (var pending in _pendingPulls.Values)
                pending.Cancel();

            _pendingPulls.Clear();
            _documentIdentifiers.Clear();
            _workspaceRegistered = false;
            _workspacePullStart = null;
            _longestWorkspacePull = TimeSpan.Zero;
            cleared = [.. _bySource.Keys];
            _bySource.Clear();
        }

        foreach (var uri in cleared)
            DiagnosticsChanged?.Invoke(uri, []);
    }

    public async ValueTask DisposeAsync()
    {
        _documents.DocumentSynced -= OnDocumentSynced;
        _documents.DocumentClosed -= OnDocumentClosed;
        OnSessionEnded();
        try
        {
            await _workspaceLoop;
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void OnDocumentSynced(DocumentUri uri, int version) => SchedulePull(uri);

    private void OnDocumentClosed(DocumentUri uri)
    {
        lock (_gate)
        {
            if (_pendingPulls.Remove(uri, out var pending))
                pending.Cancel();

            foreach (var identifier in _documentIdentifiers)
                _documentResultIds.Remove((uri, identifier));

            if (!_bySource.TryGetValue(uri, out var sources))
                return;

            foreach (var source in sources.Keys.Where(source => source is not WorkspaceSource and not PushSource).ToList())
                sources.Remove(source);
        }

        Publish(uri);
    }

    private void RefreshOpenDocuments()
    {
        List<DocumentUri> open;
        lock (_gate)
            open = [.. _documentResultIds.Keys.Select(key => key.Uri).Concat(_pendingPulls.Keys).Distinct()];

        foreach (var uri in open)
            SchedulePull(uri, debounce: false);
    }

    private void SchedulePull(DocumentUri uri, bool debounce = true)
    {
        CancellationTokenSource pull;
        lock (_gate)
        {
            if (_session is not { } session)
                return;

            if (_pendingPulls.Remove(uri, out var previous))
                previous.Cancel();

            pull = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
            _pendingPulls[uri] = pull;
        }

        _ = PullDocumentAsync(uri, debounce ? _debounce : TimeSpan.Zero, pull);
    }

    private async Task PullDocumentAsync(DocumentUri uri, TimeSpan delay, CancellationTokenSource pull)
    {
        try
        {
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, pull.Token);

            JsonRpcConnection? connection;
            List<string?> identifiers;
            lock (_gate)
            {
                connection = _connection;
                identifiers = _documentIdentifiers.Count == 0 ? [null] : [.. _documentIdentifiers];
            }

            if (connection is null)
                return;

            await Task.WhenAll(identifiers.Select(identifier => PullDocumentProviderAsync(connection, uri, identifier, pull.Token)));
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            lock (_gate)
            {
                if (_pendingPulls.TryGetValue(uri, out var current) && current == pull)
                    _pendingPulls.Remove(uri);
            }

            pull.Dispose();
        }
    }

    private async Task PullDocumentProviderAsync(JsonRpcConnection connection, DocumentUri uri, string? identifier, CancellationToken cancellationToken)
    {
        var key = (uri, identifier ?? string.Empty);
        string? previousResultId;
        lock (_gate)
            previousResultId = _documentResultIds.GetValueOrDefault(key);

        var response = await connection.SendRequestAsync(
            LspMethods.Diagnostic,
            new DocumentDiagnosticParams { TextDocument = new TextDocumentIdentifier { Uri = uri.Value }, Identifier = identifier, PreviousResultId = previousResultId },
            LspJsonContext.Default.DocumentDiagnosticParams,
            LspJsonContext.Default.DocumentDiagnosticReport,
            cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        if (response.IsFailure)
        {
            LogPullFailed(_logger, uri, identifier ?? "(padrão)", response.Error.Message);
            return;
        }

        if (response.Value is not { } report)
            return;

        lock (_gate)
        {
            if (report.ResultId is { } resultId)
                _documentResultIds[key] = resultId;
            else
                _documentResultIds.Remove(key);
        }

        if (report.Kind == DiagnosticReportKind.Full)
            Store(uri, identifier ?? string.Empty, [.. (report.Items ?? []).Select(item => item.ToEditorDiagnostic(uri))]);
    }

    private async Task RunWorkspaceLoopAsync(JsonRpcConnection connection, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            List<PreviousResultId> previous;
            bool registered;
            lock (_gate)
            {
                registered = _workspaceRegistered;
                previous = [.. _workspaceResultIds.Select(pair => new PreviousResultId { Uri = pair.Key.Value, Value = pair.Value })];
            }

            if (!registered)
            {
                await WaitForNextWorkspacePullAsync(WorkspaceRetryDelay, cancellationToken);
                continue;
            }

            var start = Stopwatch.GetTimestamp();
            using var pull = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            lock (_gate)
                (_workspacePull, _workspacePullStart) = (pull, start);

            Csharp.Editor.Core.Common.Result<WorkspaceDiagnosticReport?> response;
            try
            {
                response = await connection.SendRequestAsync(
                    LspMethods.WorkspaceDiagnostic,
                    new WorkspaceDiagnosticParams { Identifier = WorkspaceIdentifier, PreviousResultIds = previous, PartialResultToken = WorkspaceToken },
                    LspJsonContext.Default.WorkspaceDiagnosticParams,
                    LspJsonContext.Default.WorkspaceDiagnosticReport,
                    pull.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                continue;
            }
            finally
            {
                lock (_gate)
                {
                    if (_workspacePull == pull)
                        (_workspacePull, _workspacePullStart) = (null, null);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (response.IsFailure)
            {
                if (response.Error.Code == JsonRpcCodes.Disconnected)
                    return;

                if (response.Error.Code != JsonRpcCodes.FromErrorCode(JsonRpcErrorCodes.ServerCancelled))
                    LogWorkspacePullFailed(_logger, response.Error.Message);

                await WaitForNextWorkspacePullAsync(WorkspaceRetryDelay, cancellationToken);
                continue;
            }

            if (ApplyWorkspaceReport(response.Value))
                continue;

            var isChange = Stopwatch.GetElapsedTime(start) >= MinimumSilence;
            await WaitForNextWorkspacePullAsync(isChange ? WorkspaceChangedDelay : WorkspaceRetryDelay, cancellationToken);
        }
    }

    /// <summary>
    /// Intervalo entre rodadas: curto depois de uma que ficou retida (fechou porque algo mudou), longo
    /// quando o servidor responde na hora, e nenhum quando alguém precisa do resultado agora.
    /// </summary>
    private async Task WaitForNextWorkspacePullAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        Task wake;
        lock (_gate)
        {
            if (_workspaceWake.Task.IsCompleted)
                _workspaceWake = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            wake = _workspaceWake.Task;
        }

        await Task.WhenAny(Task.Delay(delay, cancellationToken), wake);
        cancellationToken.ThrowIfCancellationRequested();
    }

    private bool ApplyWorkspaceReport(WorkspaceDiagnosticReport? report)
    {
        var changed = false;
        foreach (var item in report?.Items ?? [])
        {
            if (ParseUri(item.Uri) is not { } uri)
                continue;

            lock (_gate)
            {
                if (item.ResultId is { } resultId)
                    _workspaceResultIds[uri] = resultId;
                else
                    _workspaceResultIds.Remove(uri);
            }

            if (item.Kind != DiagnosticReportKind.Full)
                continue;

            changed = true;
            Store(uri, WorkspaceSource, [.. (item.Items ?? []).Select(diagnostic => diagnostic.ToEditorDiagnostic(uri))]);
        }

        return changed;
    }

    private void Store(DocumentUri uri, string source, IReadOnlyList<EditorDiagnostic> diagnostics)
    {
        lock (_gate)
        {
            if (!_bySource.TryGetValue(uri, out var sources))
            {
                if (diagnostics.Count == 0)
                    return;

                _bySource[uri] = sources = [];
            }

            if (diagnostics.Count == 0)
                sources.Remove(source);
            else
                sources[source] = diagnostics;
        }

        Publish(uri);
    }

    private void Publish(DocumentUri uri)
    {
        IReadOnlyList<EditorDiagnostic> merged;
        lock (_gate)
        {
            if (_bySource.TryGetValue(uri, out var sources) && sources.Count == 0)
                _bySource.Remove(uri);

            merged = _bySource.TryGetValue(uri, out var remaining) ? Merge(remaining) : [];
        }

        DiagnosticsChanged?.Invoke(uri, merged);
    }

    private static DocumentUri? ParseUri(string value) => DocumentUri.Parse(value) is { IsSuccess: true } parsed ? parsed.Value : null;

    private static IReadOnlyList<EditorDiagnostic> Merge(Dictionary<string, IReadOnlyList<EditorDiagnostic>> sources) =>
        [.. sources.Values.SelectMany(list => list).Distinct()];

    [LoggerMessage(Level = LogLevel.Debug, Message = "Provider de diagnostics registrado: {Identifier} (workspace: {Workspace})")]
    private static partial void LogProviderRegistered(ILogger logger, string identifier, bool workspace);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falha no pull de diagnostics de {DocumentUri} ({Identifier}): {Reason}")]
    private static partial void LogPullFailed(ILogger logger, DocumentUri documentUri, string identifier, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falha no pull de diagnostics do workspace: {Reason}")]
    private static partial void LogWorkspacePullFailed(ILogger logger, string reason);
}