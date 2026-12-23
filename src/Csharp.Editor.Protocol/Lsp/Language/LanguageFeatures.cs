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

public static class CodeActionCodes
{
    public const string NoEdit = "code_action.no_edit";
    public const string CannotRename = "rename.not_allowed";
}

public static class LanguageCodes
{
    public const string Unavailable = "language_server_unavailable";
}

/// <summary>
/// Completion, resolve, hover, lentes de teste, navegação (definição, referências, implementações, símbolos), formatação,
/// ações rápidas e rename. Antes de cada request espera a fila do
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

    /// <summary>
    /// Texto que o Roslyn insere depois de um caractere digitado (<c>/</c> do <c>///</c> ou Enter num
    /// comentário de documentação); nulo quando não há nada a inserir.
    /// </summary>
    public async Task<Result<TextEditAtCaret?>> AutoInsertAsync(DocumentUri uri, TextPosition position, char typed, bool insertSpaces, int tabSize, CancellationToken cancellationToken)
    {
        var parameters = new JsonObject
        {
            ["_vs_textDocument"] = new JsonObject { ["uri"] = uri.Value },
            ["_vs_position"] = new JsonObject { ["line"] = position.Line, ["character"] = position.Character },
            ["_vs_ch"] = typed.ToString(),
            ["_vs_options"] = new JsonObject { ["tabSize"] = tabSize, ["insertSpaces"] = insertSpaces },
        };
        var response = await RequestAsync(LspMethods.AutoInsert, JsonSerializer.SerializeToElement(parameters, LspJsonContext.Default.JsonNode), LspJsonContext.Default.JsonElement, cancellationToken);
        return response.IsFailure ? response.Error : Result<TextEditAtCaret?>.Success(LspLanguageMapper.ToAutoInsert(response.Value));
    }

    /// <summary>Pede detalhe e documentação de um item (<c>completionItem/resolve</c>) e a edição de quando ele só se calcula ao aceitar.</summary>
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
                Edit = LspLanguageMapper.ComplexEdit(resolved) ?? entry.Edit,
            }
            : entry;
    }

    public async Task<Result<HoverInfo?>> HoverAsync(DocumentUri uri, TextPosition position, CancellationToken cancellationToken)
    {
        var response = await RequestAsync(LspMethods.Hover, Position(uri, position), LspJsonContext.Default.TextDocumentPositionParams, cancellationToken);
        return response.IsFailure ? response.Error : Result<HoverInfo?>.Success(LspLanguageMapper.ToHover(response.Value));
    }

    /// <summary>
    /// Testes e classes de teste que o Roslyn reconhece no documento (lentes <c>dotnet.test.run</c> do
    /// <c>textDocument/codeLens</c>, sem as de depurar). As outras lentes (referências) não são resolvidas.
    /// </summary>
    public async Task<Result<IReadOnlyList<TestLens>>> TestLensesAsync(DocumentUri uri, CancellationToken cancellationToken)
    {
        var response = await RequestAsync(LspMethods.CodeLens, new CodeLensParams { TextDocument = new TextDocumentIdentifier { Uri = uri.Value } }, LspJsonContext.Default.CodeLensParams, cancellationToken);
        return response.IsFailure ? response.Error : Result<IReadOnlyList<TestLens>>.Success(LspLanguageMapper.ToTestLenses(response.Value));
    }

    public async Task<Result<IReadOnlyList<DefinitionLocation>>> DefinitionAsync(DocumentUri uri, TextPosition position, CancellationToken cancellationToken)
    {
        var response = await RequestAsync(LspMethods.Definition, Position(uri, position), LspJsonContext.Default.TextDocumentPositionParams, cancellationToken);
        return response.IsFailure ? response.Error : Result<IReadOnlyList<DefinitionLocation>>.Success(LspLanguageMapper.ToDefinitions(response.Value));
    }

    /// <summary>Usos do símbolo na solução, com a declaração.</summary>
    public async Task<Result<IReadOnlyList<DefinitionLocation>>> ReferencesAsync(DocumentUri uri, TextPosition position, CancellationToken cancellationToken)
    {
        var parameters = new ReferenceParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri.Value },
            Position = LspPosition.From(position),
            Context = new ReferenceContext { IncludeDeclaration = true },
        };
        var response = await RequestAsync(LspMethods.References, parameters, LspJsonContext.Default.ReferenceParams, cancellationToken).ConfigureAwait(false);
        return response.IsFailure ? response.Error : Result<IReadOnlyList<DefinitionLocation>>.Success(LspLanguageMapper.ToDefinitions(response.Value));
    }

    /// <summary>Implementações de interface ou membro abstrato, e sobrescritas de membro virtual.</summary>
    public async Task<Result<IReadOnlyList<DefinitionLocation>>> ImplementationsAsync(DocumentUri uri, TextPosition position, CancellationToken cancellationToken)
    {
        var response = await RequestAsync(LspMethods.Implementation, Position(uri, position), LspJsonContext.Default.TextDocumentPositionParams, cancellationToken).ConfigureAwait(false);
        return response.IsFailure ? response.Error : Result<IReadOnlyList<DefinitionLocation>>.Success(LspLanguageMapper.ToDefinitions(response.Value));
    }

    /// <summary>Tipos e membros da solução cujo nome combina com <paramref name="query"/>.</summary>
    public async Task<Result<IReadOnlyList<SymbolMatch>>> SymbolsAsync(string query, CancellationToken cancellationToken)
    {
        var response = await RequestAsync(LspMethods.WorkspaceSymbol, new WorkspaceSymbolParams { Query = query }, LspJsonContext.Default.WorkspaceSymbolParams, cancellationToken).ConfigureAwait(false);
        return response.IsFailure ? response.Error : Result<IReadOnlyList<SymbolMatch>>.Success(LspLanguageMapper.ToSymbols(response.Value));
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

    /// <summary>
    /// Ações rápidas para <paramref name="range"/>, já ordenadas (correções, depois refatorações). Os
    /// diagnostics do trecho vão no contexto; o Roslyn também calcula os dele.
    /// </summary>
    public async Task<Result<IReadOnlyList<CodeActionEntry>>> CodeActionsAsync(
        DocumentUri uri,
        TextRange range,
        IReadOnlyList<Csharp.Editor.Core.Diagnostics.EditorDiagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        var response = await RequestAsync(
            LspMethods.CodeAction,
            new CodeActionParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = uri.Value },
                Range = LspRange.From(range),
                Context = new CodeActionContext { Diagnostics = [.. diagnostics.Select(ToLsp)], TriggerKind = 1 },
            },
            LspJsonContext.Default.CodeActionParams,
            cancellationToken).ConfigureAwait(false);

        return response.IsFailure ? response.Error : Result<IReadOnlyList<CodeActionEntry>>.Success(CodeActionMapper.ToEntries(response.Value));
    }

    /// <summary>A edição da ação: a que já veio, ou pedida agora por <c>codeAction/resolve</c>.</summary>
    public async Task<Result<Csharp.Editor.Core.Editing.WorkspaceChange>> ResolveCodeActionAsync(CodeActionEntry action, CancellationToken cancellationToken)
    {
        if (action.Edit is { } edit)
            return edit;

        if (action.ResolveHandle is not JsonElement handle)
            return Error.Validation($"A ação \"{action.Title}\" não tem edição.", CodeActionCodes.NoEdit);

        var response = await RequestAsync(LspMethods.CodeActionResolve, handle, LspJsonContext.Default.JsonElement, cancellationToken).ConfigureAwait(false);
        if (response.IsFailure)
            return response.Error;

        if (response.Value.ValueKind != JsonValueKind.Object || !response.Value.TryGetProperty("edit", out var editElement))
            return Error.Validation($"A ação \"{action.Title}\" precisa de uma etapa interativa que a IDE ainda não tem.", CodeActionCodes.NoEdit);

        return Editing.WorkspaceEditMapper.ToChange(editElement);
    }

    /// <summary>
    /// O símbolo em <paramref name="position"/> pode ser renomeado? Devolve o trecho do nome e o texto
    /// inicial. <paramref name="text"/> serve quando o servidor responde só o range (ou <c>defaultBehavior</c>).
    /// </summary>
    public async Task<Result<RenameTarget>> PrepareRenameAsync(DocumentUri uri, TextPosition position, DocumentText text, CancellationToken cancellationToken)
    {
        var response = await RequestAsync(LspMethods.PrepareRename, Position(uri, position), LspJsonContext.Default.TextDocumentPositionParams, cancellationToken).ConfigureAwait(false);
        if (response.IsFailure)
            return response.Error.Type == ErrorType.Protocol ? CannotRenameError(response.Error.Message) : response.Error;

        var value = response.Value;
        if (value.ValueKind != JsonValueKind.Object)
            return CannotRenameError(null);

        if (value.TryGetProperty("range", out var rangeElement) && rangeElement.Deserialize(LspJsonContext.Default.LspRange) is { } withPlaceholder)
        {
            var range = withPlaceholder.ToTextRange();
            return new RenameTarget(range, LspLanguageMapper.String(value, "placeholder") ?? Slice(text, range));
        }

        if (value.TryGetProperty("start", out _) && value.Deserialize(LspJsonContext.Default.LspRange) is { } plain)
        {
            var range = plain.ToTextRange();
            return new RenameTarget(range, Slice(text, range));
        }

        return CannotRenameError(null);
    }

    /// <summary>Edição de workspace que renomeia o símbolo em todos os arquivos.</summary>
    public async Task<Result<Csharp.Editor.Core.Editing.WorkspaceChange>> RenameAsync(DocumentUri uri, TextPosition position, string newName, CancellationToken cancellationToken)
    {
        var response = await RequestAsync(
            LspMethods.Rename,
            new RenameParams { TextDocument = new TextDocumentIdentifier { Uri = uri.Value }, Position = LspPosition.From(position), NewName = newName },
            LspJsonContext.Default.RenameParams,
            cancellationToken).ConfigureAwait(false);

        if (response.IsFailure)
            return response.Error.Type == ErrorType.Protocol ? CannotRenameError(response.Error.Message) : response.Error;

        return Editing.WorkspaceEditMapper.ToChange(response.Value);
    }

    private static string Slice(DocumentText text, TextRange range)
    {
        var start = text.ToOffset(range.Start);
        return text.Content[start..Math.Max(start, text.ToOffset(range.End))];
    }

    private static Error CannotRenameError(string? detail) =>
        Error.Validation(detail is { Length: > 0 } ? $"Não é possível renomear aqui: {detail}" : "Não é possível renomear este elemento.", CodeActionCodes.CannotRename);

    private static JsonElement ToLsp(Csharp.Editor.Core.Diagnostics.EditorDiagnostic diagnostic) =>
        JsonSerializer.SerializeToElement(
            new LspDiagnosticOut
            {
                Range = LspRange.From(diagnostic.Range),
                Severity = (int)diagnostic.Severity,
                Code = diagnostic.Code,
                Source = diagnostic.Source,
                Message = diagnostic.Message,
            },
            LspJsonContext.Default.LspDiagnosticOut);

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