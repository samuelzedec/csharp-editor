using System.Text.Json;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Editing;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Lsp.Messages;

namespace Csharp.Editor.Protocol.Lsp.Editing;

/// <summary>
/// Converte o <c>WorkspaceEdit</c> do LSP no <see cref="WorkspaceChange"/> do Core. Aceita <c>changes</c>
/// (mapa uri → edições) e <c>documentChanges</c> (lista mista de edições e operações de arquivo,
/// separadas por <c>kind</c>); quando os dois vêm, <c>documentChanges</c> vence, como manda a spec.
/// </summary>
public static class WorkspaceEditMapper
{
    public const string InvalidEditCode = "workspace_edit.invalid";

    public static Result<WorkspaceChange> ToChange(JsonElement edit)
    {
        if (edit.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return WorkspaceChange.Empty;

        if (edit.ValueKind != JsonValueKind.Object)
            return Invalid("o edit não é um objeto");

        try
        {
            if (edit.TryGetProperty("documentChanges", out var documentChanges) && documentChanges.ValueKind == JsonValueKind.Array)
                return FromDocumentChanges(documentChanges);

            if (edit.TryGetProperty("changes", out var changes) && changes.ValueKind == JsonValueKind.Object)
                return FromChanges(changes);

            return WorkspaceChange.Empty;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return Invalid(exception.Message);
        }
    }

    /// <summary>Edições soltas de um documento (resposta de <c>textDocument/formatting</c>).</summary>
    public static Result<IReadOnlyList<TextChange>> ToTextChanges(JsonElement edits)
    {
        if (edits.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return Array.Empty<TextChange>();

        try
        {
            return edits.Deserialize(LspJsonContext.Default.IReadOnlyListLspTextEdit) is { } list
                ? list.Select(ToTextChange).ToList()
                : Invalid("lista de edições inválida");
        }
        catch (JsonException exception)
        {
            return Invalid(exception.Message);
        }
    }

    private static Result<WorkspaceChange> FromChanges(JsonElement changes)
    {
        List<WorkspaceOperation> operations = [];
        foreach (var property in changes.EnumerateObject())
        {
            var uri = DocumentUri.Parse(property.Name);
            var edits = ToTextChanges(property.Value);
            if (uri.IsFailure || edits.IsFailure)
                return Invalid($"edições inválidas para '{property.Name}'");

            operations.Add(new DocumentEdits(uri.Value!, null, edits.Value!));
        }

        return new WorkspaceChange(operations);
    }

    private static Result<WorkspaceChange> FromDocumentChanges(JsonElement documentChanges)
    {
        List<WorkspaceOperation> operations = [];
        foreach (var item in documentChanges.EnumerateArray())
        {
            var operation = item.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String
                ? FileOperation(kind.GetString(), item)
                : DocumentEdit(item);

            if (operation.IsFailure)
                return operation.Error;

            operations.Add(operation.Value!);
        }

        return new WorkspaceChange(operations);
    }

    private static Result<WorkspaceOperation> DocumentEdit(JsonElement item)
    {
        if (!item.TryGetProperty("textDocument", out var document) || !document.TryGetProperty("uri", out var uriElement)
            || DocumentUri.Parse(uriElement.GetString() ?? string.Empty) is not { IsSuccess: true } uri
            || !item.TryGetProperty("edits", out var editsElement))
            return Invalid("TextDocumentEdit sem textDocument.uri ou edits");

        int? version = document.TryGetProperty("version", out var versionElement) && versionElement.ValueKind == JsonValueKind.Number
            ? versionElement.GetInt32()
            : null;
        var edits = ToTextChanges(editsElement);
        return edits.IsSuccess ? new DocumentEdits(uri.Value!, version, edits.Value!) : edits.Error;
    }

    private static Result<WorkspaceOperation> FileOperation(string? kind, JsonElement item)
    {
        var options = item.TryGetProperty("options", out var element) && element.ValueKind == JsonValueKind.Object ? element : default;
        bool Option(string name) => options.ValueKind == JsonValueKind.Object && options.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
        Result<DocumentUri> UriOf(string name) =>
            item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { } text
                ? DocumentUri.Parse(text)
                : Error.Validation($"'{name}' ausente", InvalidEditCode);

        switch (kind)
        {
            case "create" when UriOf("uri") is { IsSuccess: true } uri:
                return new CreateFileOperation(uri.Value!, Option("overwrite"), Option("ignoreIfExists"));
            case "rename" when UriOf("oldUri") is { IsSuccess: true } oldUri && UriOf("newUri") is { IsSuccess: true } newUri:
                return new RenameFileOperation(oldUri.Value!, newUri.Value!, Option("overwrite"), Option("ignoreIfExists"));
            case "delete" when UriOf("uri") is { IsSuccess: true } uri:
                return new DeleteFileOperation(uri.Value!, Option("ignoreIfNotExists"));
            default:
                return Invalid($"operação de arquivo '{kind}' inválida");
        }
    }

    private static TextChange ToTextChange(LspTextEdit edit) => new(edit.Range.ToTextRange(), edit.NewText);

    private static Error Invalid(string detail) => Error.Protocol($"WorkspaceEdit inválido: {detail}.", InvalidEditCode);
}