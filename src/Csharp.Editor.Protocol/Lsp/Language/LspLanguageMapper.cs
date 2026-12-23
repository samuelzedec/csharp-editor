using System.Text.Json;
using System.Text.Json.Nodes;

using Csharp.Editor.Core.Language;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Lsp.Messages;

namespace Csharp.Editor.Protocol.Lsp.Language;

/// <summary>
/// Converte as respostas LSP (que têm várias formas possíveis) nos modelos do Core. Lidas como
/// <see cref="JsonElement"/> porque são uniões: lista ou objeto, <c>Location</c> ou <c>LocationLink</c>…
/// </summary>
public static class LspLanguageMapper
{
    public static CompletionList ToCompletionList(JsonElement result)
    {
        JsonElement items;
        var isIncomplete = false;
        JsonElement? defaultData = null;
        switch (result.ValueKind)
        {
            case JsonValueKind.Array:
                items = result;
                break;
            case JsonValueKind.Object when result.TryGetProperty("items", out var list) && list.ValueKind == JsonValueKind.Array:
                items = list;
                isIncomplete = result.TryGetProperty("isIncomplete", out var incomplete) && incomplete.ValueKind == JsonValueKind.True;
                if (result.TryGetProperty("itemDefaults", out var defaults) && defaults.ValueKind == JsonValueKind.Object && defaults.TryGetProperty("data", out var data))
                    defaultData = data;
                break;
            default:
                return CompletionList.Empty;
        }

        var entries = new List<CompletionEntry>(items.GetArrayLength());
        foreach (var item in items.EnumerateArray())
        {
            if (String(item, "label") is not { } label)
                continue;

            var kind = item.TryGetProperty("kind", out var kindElement) && kindElement.TryGetInt32(out var lspKind) && lspKind is >= 1 and <= 25
                ? (CompletionKind)(lspKind - 1)
                : CompletionKind.Text;
            var handle = JsonObject.Create(item);
            if (handle is not null && !handle.ContainsKey("data") && defaultData is { } shared)
                handle["data"] = JsonNode.Parse(shared.GetRawText());

            entries.Add(new CompletionEntry(
                label,
                kind,
                String(item, "detail"),
                Markup(item, "documentation"),
                InsertText(item),
                String(item, "filterText"),
                String(item, "sortText"),
                handle));
        }

        return new CompletionList(entries, isIncomplete);
    }

    /// <summary>Lentes <c>dotnet.test.run</c> sem depurador; o título vem traduzido, então não serve para filtrar.</summary>
    public static IReadOnlyList<TestLens> ToTestLenses(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Array)
            return [];

        List<TestLens> lenses = [];
        foreach (var lens in result.EnumerateArray())
        {
            if (lens.ValueKind != JsonValueKind.Object
                || !lens.TryGetProperty("command", out var command)
                || command.ValueKind != JsonValueKind.Object
                || String(command, "command") != RoslynMethods.RunTestsCommand
                || IsDebug(command)
                || !lens.TryGetProperty("range", out var rangeElement)
                || rangeElement.ValueKind != JsonValueKind.Object
                || rangeElement.Deserialize(LspJsonContext.Default.LspRange)?.ToTextRange() is not { } range)
                continue;

            lenses.Add(new TestLens(range));
        }

        return lenses;

        static bool IsDebug(JsonElement command) =>
            command.TryGetProperty("arguments", out var arguments)
            && arguments.ValueKind == JsonValueKind.Array
            && arguments.EnumerateArray().Any(argument => argument.ValueKind == JsonValueKind.Object
                && argument.TryGetProperty("attachDebugger", out var debug)
                && debug.ValueKind == JsonValueKind.True);
    }

    public static HoverInfo? ToHover(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("contents", out var contents))
            return null;

        var text = MarkupText(contents);
        if (string.IsNullOrWhiteSpace(text))
            return null;

        TextRange? range = result.TryGetProperty("range", out var rangeElement) && rangeElement.ValueKind == JsonValueKind.Object
            ? rangeElement.Deserialize(LspJsonContext.Default.LspRange)?.ToTextRange()
            : null;
        return new HoverInfo(MarkdownText.ToPlainText(text).Trim(), range);
    }

    /// <summary>
    /// <c>Location</c>, <c>Location[]</c> ou <c>LocationLink[]</c>. Arquivo gerado pelo servidor a partir de
    /// metadata (pasta <c>MetadataAsSource</c>, sem fonte na solução) é marcado como metadata.
    /// </summary>
    public static IReadOnlyList<DefinitionLocation> ToDefinitions(JsonElement result)
    {
        var locations = new List<DefinitionLocation>();
        if (result.ValueKind == JsonValueKind.Object)
            Add(result);
        else if (result.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in result.EnumerateArray())
                Add(item);
        }

        return locations;

        void Add(JsonElement location)
        {
            var uriText = String(location, "uri") ?? String(location, "targetUri");
            var rangeElement = location.TryGetProperty("range", out var range) ? range
                : location.TryGetProperty("targetSelectionRange", out var selection) ? selection
                : default;
            if (uriText is null || rangeElement.ValueKind != JsonValueKind.Object || DocumentUri.Parse(uriText) is not { IsSuccess: true } uri)
                return;

            var textRange = rangeElement.Deserialize(LspJsonContext.Default.LspRange)?.ToTextRange() ?? default;
            var isMetadata = !uriText.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
                || uriText.Contains("MetadataAsSource", StringComparison.OrdinalIgnoreCase);
            locations.Add(new DefinitionLocation(uri.Value, textRange, isMetadata));
        }
    }

    /// <summary><c>SymbolInformation[]</c> ou <c>WorkspaceSymbol[]</c>; item sem posição é ignorado.</summary>
    public static IReadOnlyList<SymbolMatch> ToSymbols(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Array)
            return [];

        var symbols = new List<SymbolMatch>(result.GetArrayLength());
        foreach (var item in result.EnumerateArray())
        {
            if (String(item, "name") is not { } name || !item.TryGetProperty("location", out var location) || ToDefinitions(location) is not [var target])
                continue;

            var kind = item.TryGetProperty("kind", out var value) && value.TryGetInt32(out var number) ? SymbolKind(number) : "symbol";
            symbols.Add(new SymbolMatch(name, kind, String(item, "containerName"), target));
        }

        return symbols;
    }

    private static string SymbolKind(int kind) => kind switch
    {
        2 or 3 or 4 => "namespace",
        5 => "class",
        6 => "method",
        7 => "property",
        8 => "field",
        9 => "constructor",
        10 => "enum",
        11 => "interface",
        12 => "function",
        13 => "variable",
        14 => "constant",
        22 => "enum member",
        23 => "struct",
        24 => "event",
        25 => "operator",
        26 => "type parameter",
        _ => "symbol",
    };

    public static string? String(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    public static string? Markup(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && MarkupText(value) is { Length: > 0 } text
            ? MarkdownText.ToPlainText(text).Trim()
            : null;

    private static string? MarkupText(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Object => String(value, "value"),
        JsonValueKind.Array => string.Join("\n\n", value.EnumerateArray().Select(MarkupText).Where(text => !string.IsNullOrWhiteSpace(text))),
        _ => null,
    };

    /// <summary>
    /// Edição do comando <c>roslyn.client.completionComplexEdit</c> que o resolve devolve: argumentos
    /// documento, <c>TextEdit</c>, se é snippet e a posição final do cursor.
    /// </summary>
    public static TextEditAtCaret? ComplexEdit(JsonElement resolved)
    {
        if (!resolved.TryGetProperty("command", out var command) || command.ValueKind != JsonValueKind.Object
            || String(command, "command") != LspMethods.CompletionComplexEditCommand
            || !command.TryGetProperty("arguments", out var arguments) || arguments.ValueKind != JsonValueKind.Array
            || arguments.GetArrayLength() < 2 || Edit(arguments[1]) is not { } edit)
            return null;

        var isSnippet = arguments.GetArrayLength() > 2 && arguments[2].ValueKind == JsonValueKind.True;
        int? caret = arguments.GetArrayLength() > 3 && arguments[3].TryGetInt32(out var offset) ? offset : null;
        return new TextEditAtCaret(edit.Range, edit.NewText, isSnippet, caret);
    }

    /// <summary>Resposta de <c>textDocument/_vs_onAutoInsert</c>: <c>_vs_textEdit</c> e o formato (2 = snippet).</summary>
    public static TextEditAtCaret? ToAutoInsert(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("_vs_textEdit", out var textEdit) || Edit(textEdit) is not { } edit)
            return null;

        var isSnippet = result.TryGetProperty("_vs_textEditFormat", out var format) && format.TryGetInt32(out var kind) && kind == 2;
        return new TextEditAtCaret(edit.Range, edit.NewText, isSnippet);
    }

    private static (TextRange Range, string NewText)? Edit(JsonElement edit) =>
        edit.ValueKind == JsonValueKind.Object
        && String(edit, "newText") is { } newText
        && edit.TryGetProperty("range", out var range) && range.ValueKind == JsonValueKind.Object
        && range.Deserialize(LspJsonContext.Default.LspRange)?.ToTextRange() is { } textRange
            ? (textRange, newText)
            : null;

    private static string? InsertText(JsonElement item)
    {
        if (String(item, "textEditText") is { } editText)
            return editText;

        if (item.TryGetProperty("textEdit", out var edit) && String(edit, "newText") is { } newText)
            return newText;

        return String(item, "insertText");
    }
}