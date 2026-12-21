using System.Text.Json;

using Csharp.Editor.Core.Language;
using Csharp.Editor.Protocol.Lsp.Editing;

namespace Csharp.Editor.Protocol.Lsp.Language;

/// <summary>
/// Converte a resposta de <c>textDocument/codeAction</c> em <see cref="CodeActionEntry"/>. O Roslyn manda
/// as ações sem <c>edit</c> (vem no <c>codeAction/resolve</c>) e os grupos em <c>data.NestedCodeActions</c>;
/// ações "corrigir tudo" pedem um comando de cliente que a IDE ainda não implementa.
/// </summary>
public static class CodeActionMapper
{
    public const string FixAllCommand = "roslyn.client.fixAllCodeAction";
    public const string NestedCommand = "roslyn.client.nestedCodeAction";
    public const string FixAllUnsupported = "Corrigir em todo o documento/projeto chega numa próxima fase.";

    public static IReadOnlyList<CodeActionEntry> ToEntries(JsonElement response)
    {
        if (response.ValueKind != JsonValueKind.Array)
            return [];

        List<CodeActionEntry> entries = [];
        foreach (var item in response.EnumerateArray())
        {
            if (ToEntry(item) is { } entry)
                entries.Add(entry);
        }

        return CodeActionOrdering.Sort(entries);
    }

    private static CodeActionEntry? ToEntry(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object || LspLanguageMapper.String(item, "title") is not { Length: > 0 } title)
            return null;

        // Command solto (sem ser CodeAction) não tem kind nem edit: a IDE não executa comandos de servidor ainda.
        if (item.TryGetProperty("command", out var command) && command.ValueKind == JsonValueKind.String)
            return null;

        var category = Category(LspLanguageMapper.String(item, "kind"));
        var preferred = item.TryGetProperty("isPreferred", out var isPreferred) && isPreferred.ValueKind == JsonValueKind.True;
        var commandName = item.TryGetProperty("command", out var commandObject) && commandObject.ValueKind == JsonValueKind.Object
            ? LspLanguageMapper.String(commandObject, "command")
            : null;

        string? disabled = item.TryGetProperty("disabled", out var disabledElement) && disabledElement.ValueKind == JsonValueKind.Object
            ? LspLanguageMapper.String(disabledElement, "reason") ?? "Indisponível."
            : null;
        if (commandName == FixAllCommand)
            disabled ??= FixAllUnsupported;

        if (item.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
            && data.TryGetProperty("NestedCodeActions", out var nested) && nested.ValueKind == JsonValueKind.Array && nested.GetArrayLength() > 0)
        {
            var children = nested.EnumerateArray().Select(ToEntry).OfType<CodeActionEntry>().ToList();
            return new CodeActionEntry(title, category, preferred, Children: children, DisabledReason: disabled);
        }

        var edit = item.TryGetProperty("edit", out var editElement) && WorkspaceEditMapper.ToChange(editElement) is { IsSuccess: true } change
            ? change.Value
            : null;

        return new CodeActionEntry(title, category, preferred, edit, ResolveHandle: edit is null ? item.Clone() : null, DisabledReason: disabled);
    }

    private static CodeActionCategory Category(string? kind) => kind switch
    {
        null or "" => CodeActionCategory.Other,
        _ when kind.StartsWith("quickfix", StringComparison.Ordinal) => CodeActionCategory.QuickFix,
        _ when kind.StartsWith("refactor", StringComparison.Ordinal) => CodeActionCategory.Refactoring,
        _ => CodeActionCategory.Other,
    };
}