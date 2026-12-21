using System.Text.Json;
using System.Text.Json.Nodes;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Language;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.JsonRpc;
using Csharp.Editor.Protocol.Lsp.Client;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Lsp.Messages;

namespace Csharp.Editor.Protocol.Lsp.Language;

public static class LanguageCodes
{
    public const string Unavailable = "language_server_unavailable";
}

/// <summary>
/// Completion, resolve, hover, definição e formatação. Antes de cada request espera a fila do
/// <see cref="DocumentSyncFeature"/> esvaziar, para o servidor responder sobre o texto atual. Cancelar o
/// token manda <c>$/cancelRequest</c> (request obsoleto).
/// </summary>
public sealed class LanguageFeatures(DocumentSyncFeature documents) : ILanguageServerFeature
{
    private JsonRpcConnection? _connection;

    public bool IsAvailable => _connection is not null;

    public void Configure(JsonRpcConnection connection)
    {
    }

    public Task OnSessionReadyAsync(JsonRpcConnection connection, CancellationToken cancellationToken)
    {
        _connection = connection;
        return Task.CompletedTask;
    }

    public void OnSessionEnded() => _connection = null;

    public async Task<Result<CompletionList>> CompletionAsync(DocumentUri uri, TextPosition position, char? triggerCharacter, CancellationToken cancellationToken)
    {
        var response = await RequestAsync(
            LspMethods.Completion,
            new CompletionParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = uri.Value },
                Position = LspPosition.From(position),
                Context = triggerCharacter is { } trigger
                    ? new CompletionContext { TriggerKind = 2, TriggerCharacter = trigger.ToString() }
                    : new CompletionContext { TriggerKind = 1 },
            },
            LspJsonContext.Default.CompletionParams,
            cancellationToken);

        return response.IsFailure ? response.Error : Result<CompletionList>.Success(LspLanguageMapper.ToCompletionList(response.Value));
    }

    /// <summary>Pede detalhe e documentação de um item (<c>completionItem/resolve</c>).</summary>
    public async Task<Result<CompletionEntry>> ResolveAsync(CompletionEntry entry, CancellationToken cancellationToken)
    {
        if (entry.ResolveHandle is not JsonObject item)
            return entry;

        var response = await RequestAsync(LspMethods.CompletionResolve, JsonSerializer.SerializeToElement(item, LspJsonContext.Default.JsonNode), LspJsonContext.Default.JsonElement, cancellationToken);
        if (response.IsFailure)
            return response.Error;

        return response.Value is { ValueKind: JsonValueKind.Object } resolved
            ? entry with
            {
                Detail = LspLanguageMapper.String(resolved, "detail") ?? entry.Detail,
                Documentation = LspLanguageMapper.Markup(resolved, "documentation") ?? entry.Documentation,
            }
            : entry;
    }

    public async Task<Result<HoverInfo?>> HoverAsync(DocumentUri uri, TextPosition position, CancellationToken cancellationToken)
    {
        var response = await RequestAsync(LspMethods.Hover, Position(uri, position), LspJsonContext.Default.TextDocumentPositionParams, cancellationToken);
        return response.IsFailure ? response.Error : Result<HoverInfo?>.Success(LspLanguageMapper.ToHover(response.Value));
    }

    public async Task<Result<IReadOnlyList<DefinitionLocation>>> DefinitionAsync(DocumentUri uri, TextPosition position, CancellationToken cancellationToken)
    {
        var response = await RequestAsync(LspMethods.Definition, Position(uri, position), LspJsonContext.Default.TextDocumentPositionParams, cancellationToken);
        return response.IsFailure ? response.Error : Result<IReadOnlyList<DefinitionLocation>>.Success(LspLanguageMapper.ToDefinitions(response.Value));
    }

    /// <summary>
    /// Formata o documento inteiro (<paramref name="range"/> nulo) ou um trecho. As regras vêm do Roslyn,
    /// que lê o <c>.editorconfig</c>; <paramref name="tabSize"/>/<paramref name="insertSpaces"/> só valem
    /// quando o <c>.editorconfig</c> não define. As edições são relativas ao texto atual do documento.
    /// </summary>
    public async Task<Result<IReadOnlyList<TextChange>>> FormatAsync(DocumentUri uri, TextRange? range, int tabSize, bool insertSpaces, CancellationToken cancellationToken)
    {
        var document = new TextDocumentIdentifier { Uri = uri.Value };
        var options = new FormattingOptions { TabSize = tabSize, InsertSpaces = insertSpaces };
        var response = range is { } selected
            ? await RequestAsync(LspMethods.RangeFormatting, new DocumentRangeFormattingParams { TextDocument = document, Range = LspRange.From(selected), Options = options }, LspJsonContext.Default.DocumentRangeFormattingParams, cancellationToken).ConfigureAwait(false)
            : await RequestAsync(LspMethods.Formatting, new DocumentFormattingParams { TextDocument = document, Options = options }, LspJsonContext.Default.DocumentFormattingParams, cancellationToken).ConfigureAwait(false);

        return response.IsFailure ? response.Error : Editing.WorkspaceEditMapper.ToTextChanges(response.Value);
    }

    private static TextDocumentPositionParams Position(DocumentUri uri, TextPosition position) =>
        new() { TextDocument = new TextDocumentIdentifier { Uri = uri.Value }, Position = LspPosition.From(position) };

    private async Task<Result<JsonElement>> RequestAsync<TParams>(string method, TParams parameters, System.Text.Json.Serialization.Metadata.JsonTypeInfo<TParams> paramsType, CancellationToken cancellationToken)
    {
        await documents.FlushAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        if (_connection is not { } connection)
            return Error.Unavailable("O servidor de linguagem ainda não está pronto.", LanguageCodes.Unavailable);

        var response = await connection.SendRequestAsync(method, parameters, paramsType, LspJsonContext.Default.JsonElement, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return response.IsFailure ? response.Error : Result<JsonElement>.Success(response.Value);
    }
}