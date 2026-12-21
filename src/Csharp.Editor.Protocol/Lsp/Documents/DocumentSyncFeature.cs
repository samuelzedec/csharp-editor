using System.Threading.Channels;

using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.JsonRpc;
using Csharp.Editor.Protocol.Lsp.Client;
using Csharp.Editor.Protocol.Lsp.Messages;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.Protocol.Lsp.Documents;

/// <summary>
/// Sincronização de documentos com o servidor: <c>didOpen</c>, <c>didChange</c> incremental com
/// versão, <c>didSave</c> e <c>didClose</c>. Os chamadores (UI) só enfileiram eventos, sem esperar;
/// uma única tarefa de fundo aplica e envia na ordem. Mantém o texto atual de cada documento aberto
/// para reabri-los quando o servidor reinicia.
/// </summary>
public sealed partial class DocumentSyncFeature : ILanguageServerFeature, IAsyncDisposable
{
    private readonly Channel<DocumentEvent> _events = Channel.CreateUnbounded<DocumentEvent>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Dictionary<DocumentUri, OpenDocument> _documents = [];
    private readonly ILogger _logger;
    private readonly Task _loop;
    private JsonRpcConnection? _connection;

    public DocumentSyncFeature(ILogger<DocumentSyncFeature>? logger = null)
    {
        _logger = logger ?? NullLogger<DocumentSyncFeature>.Instance;
        _loop = Task.Run(ProcessAsync);
    }

    /// <summary>Documento enviado ao servidor (didOpen, didChange ou reabertura), com a versão enviada.</summary>
    public event Action<DocumentUri, int>? DocumentSynced;

    /// <summary>Documento fechado no servidor (didClose).</summary>
    public event Action<DocumentUri>? DocumentClosed;

    public void Open(DocumentUri uri, string languageId, string text) => Post(new OpenEvent(uri, languageId, text));

    /// <param name="version">Versão do documento depois das mudanças; precisa crescer a cada chamada.</param>
    public void Change(DocumentUri uri, int version, IReadOnlyList<TextChange> changes) => Post(new ChangeEvent(uri, version, changes));

    public void Save(DocumentUri uri) => Post(new SaveEvent(uri));

    public void Close(DocumentUri uri) => Post(new CloseEvent(uri));

    /// <summary>Espera tudo o que já foi enfileirado ser processado (usado em testes e no desligamento).</summary>
    public Task FlushAsync()
    {
        var flushed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(new FlushEvent(flushed));
        return flushed.Task;
    }

    /// <summary>Instantâneo do estado sincronizado (para testes e diagnóstico).</summary>
    public async Task<IReadOnlyDictionary<DocumentUri, (int Version, string Text)>> SnapshotAsync()
    {
        var snapshot = new TaskCompletionSource<IReadOnlyDictionary<DocumentUri, (int, string)>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(new SnapshotEvent(snapshot));
        return await snapshot.Task;
    }

    public void Configure(JsonRpcConnection connection)
    {
    }

    public Task OnSessionReadyAsync(JsonRpcConnection connection, CancellationToken cancellationToken)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(new SessionStartedEvent(connection, ready));
        return ready.Task.WaitAsync(cancellationToken);
    }

    public void OnSessionEnded() => Post(new SessionEndedEvent());

    public async ValueTask DisposeAsync()
    {
        _events.Writer.TryComplete();
        await _loop;
    }

    private void Post(DocumentEvent documentEvent) => _events.Writer.TryWrite(documentEvent);

    private async Task ProcessAsync()
    {
        await foreach (var documentEvent in _events.Reader.ReadAllAsync())
        {
            try
            {
                await HandleAsync(documentEvent);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogSyncFailed(_logger, exception);
            }
        }
    }

    private async Task HandleAsync(DocumentEvent documentEvent)
    {
        switch (documentEvent)
        {
            case OpenEvent open:
                _documents[open.Uri] = new OpenDocument(open.LanguageId, 1, new DocumentText(open.Text));
                await SendOpenAsync(open.Uri, _documents[open.Uri]);
                NotifySynced(open.Uri, 1);
                break;

            case ChangeEvent change when _documents.TryGetValue(change.Uri, out var document):
                if (change.Version <= document.Version)
                {
                    LogStaleVersion(_logger, change.Uri, change.Version, document.Version);
                    break;
                }

                _documents[change.Uri] = document with { Version = change.Version, Text = document.Text.Apply(change.Changes) };
                await SendAsync(LspMethods.DidChange, new DidChangeTextDocumentParams
                {
                    TextDocument = new VersionedTextDocumentIdentifier { Uri = change.Uri.Value, Version = change.Version },
                    ContentChanges = [.. change.Changes.Select(c => new TextDocumentContentChangeEvent { Range = LspRange.From(c.Range), Text = c.Text })],
                }, LspJsonContext.Default.DidChangeTextDocumentParams);
                NotifySynced(change.Uri, change.Version);
                break;

            case SaveEvent save when _documents.ContainsKey(save.Uri):
                await SendAsync(LspMethods.DidSave, new DidSaveTextDocumentParams { TextDocument = new TextDocumentIdentifier { Uri = save.Uri.Value } }, LspJsonContext.Default.DidSaveTextDocumentParams);
                break;

            case CloseEvent close when _documents.Remove(close.Uri):
                await SendAsync(LspMethods.DidClose, new DidCloseTextDocumentParams { TextDocument = new TextDocumentIdentifier { Uri = close.Uri.Value } }, LspJsonContext.Default.DidCloseTextDocumentParams);
                DocumentClosed?.Invoke(close.Uri);
                break;

            case SessionStartedEvent started:
                _connection = started.Connection;
                foreach (var (uri, document) in _documents)
                {
                    await SendOpenAsync(uri, document);
                    NotifySynced(uri, document.Version);
                }

                LogReopened(_logger, _documents.Count);
                started.Ready.TrySetResult();
                break;

            case SessionEndedEvent:
                _connection = null;
                break;

            case FlushEvent flush:
                flush.Done.TrySetResult();
                break;

            case SnapshotEvent snapshot:
                snapshot.Result.TrySetResult(_documents.ToDictionary(pair => pair.Key, pair => (pair.Value.Version, pair.Value.Text.Content)));
                break;
        }
    }

    private void NotifySynced(DocumentUri uri, int version)
    {
        if (_connection is not null)
            DocumentSynced?.Invoke(uri, version);
    }

    private Task SendOpenAsync(DocumentUri uri, OpenDocument document) =>
        SendAsync(LspMethods.DidOpen, new DidOpenTextDocumentParams
        {
            TextDocument = new TextDocumentItem { Uri = uri.Value, LanguageId = document.LanguageId, Version = document.Version, Text = document.Text.Content },
        }, LspJsonContext.Default.DidOpenTextDocumentParams);

    private async Task SendAsync<TParams>(string method, TParams parameters, System.Text.Json.Serialization.Metadata.JsonTypeInfo<TParams> typeInfo)
    {
        if (_connection is not { } connection)
            return;

        try
        {
            await connection.SendNotificationAsync(method, parameters, typeInfo, CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
            LogSendFailed(_logger, method, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha na sincronização de documentos")]
    private static partial void LogSyncFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falha ao enviar {Method}; o documento será reaberto quando o servidor voltar")]
    private static partial void LogSendFailed(ILogger logger, string method, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Mudança descartada em {DocumentUri}: versão {Version} não é maior que {CurrentVersion}")]
    private static partial void LogStaleVersion(ILogger logger, DocumentUri documentUri, int version, int currentVersion);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} documento(s) reaberto(s) no servidor")]
    private static partial void LogReopened(ILogger logger, int count);

    private sealed record OpenDocument(string LanguageId, int Version, DocumentText Text);

    private abstract record DocumentEvent;

    private sealed record OpenEvent(DocumentUri Uri, string LanguageId, string Text) : DocumentEvent;

    private sealed record ChangeEvent(DocumentUri Uri, int Version, IReadOnlyList<TextChange> Changes) : DocumentEvent;

    private sealed record SaveEvent(DocumentUri Uri) : DocumentEvent;

    private sealed record CloseEvent(DocumentUri Uri) : DocumentEvent;

    private sealed record SessionStartedEvent(JsonRpcConnection Connection, TaskCompletionSource Ready) : DocumentEvent;

    private sealed record SessionEndedEvent : DocumentEvent;

    private sealed record FlushEvent(TaskCompletionSource Done) : DocumentEvent;

    private sealed record SnapshotEvent(TaskCompletionSource<IReadOnlyDictionary<DocumentUri, (int, string)>> Result) : DocumentEvent;
}