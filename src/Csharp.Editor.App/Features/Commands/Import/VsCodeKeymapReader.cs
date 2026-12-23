using System.Text.Json;

using Csharp.Editor.Core.Common;

namespace Csharp.Editor.App.Features.Commands.Import;

/// <summary>
/// Lê o <c>keybindings.json</c> do VS Code. Ids das ações conferidos em
/// code.visualstudio.com/docs/reference/default-keybindings (2026-12-22).
/// </summary>
internal static class VsCodeKeymapReader
{
    public static readonly IReadOnlyDictionary<string, string> Actions = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["workbench.action.files.openFile"] = CommandIds.SolutionOpen,
        ["workbench.action.openSettings"] = CommandIds.SettingsOpen,
        ["workbench.action.openGlobalKeybindings"] = CommandIds.KeymapOpenUserFile,
        ["workbench.action.terminal.openNativeConsole"] = CommandIds.TerminalOpenExternal,
        ["workbench.action.files.copyPathOfActiveFile"] = CommandIds.ExplorerCopyPath,
        ["workbench.action.files.revealActiveFileInWindows"] = CommandIds.ExplorerReveal,
        ["editor.action.rename"] = CommandIds.CodeRename,
        ["editor.action.revealDefinition"] = CommandIds.EditorGoToDefinition,
        ["workbench.action.closeActiveEditor"] = CommandIds.EditorCloseTab,
        ["workbench.action.files.save"] = CommandIds.EditorSave,
        ["saveAll"] = CommandIds.EditorSaveAll,
        ["undo"] = CommandIds.EditUndo,
        ["redo"] = CommandIds.EditRedo,
        ["editor.action.clipboardCutAction"] = CommandIds.EditCut,
        ["editor.action.clipboardCopyAction"] = CommandIds.EditCopy,
        ["editor.action.clipboardPasteAction"] = CommandIds.EditPaste,
        ["editor.action.commentLine"] = CommandIds.EditorToggleComment,
        ["editor.action.formatDocument"] = CommandIds.CodeFormatDocument,
        ["editor.action.formatSelection"] = CommandIds.CodeFormatSelection,
        ["editor.action.quickFix"] = CommandIds.CodeQuickActions,
        ["editor.action.triggerSuggest"] = CommandIds.EditorTriggerCompletion,
        ["markdown.togglePreview"] = CommandIds.MarkdownTogglePreview,
        ["workbench.view.explorer"] = CommandIds.ViewToggleExplorer,
        ["workbench.actions.view.problems"] = CommandIds.ViewToggleProblems,
        ["workbench.action.terminal.toggleTerminal"] = CommandIds.ViewToggleTerminal,
        ["workbench.action.showCommands"] = CommandIds.CommandsPalette,
        ["workbench.action.quickOpen"] = CommandIds.SearchFiles,
        ["workbench.action.showAllSymbols"] = CommandIds.SearchSymbols,
    };

    private static readonly Dictionary<string, string> Contexts = new(StringComparer.Ordinal)
    {
        ["editorTextFocus"] = CommandContexts.Editor,
        ["editorFocus"] = CommandContexts.Editor,
        ["terminalFocus"] = CommandContexts.Terminal,
        ["filesExplorerFocus"] = CommandContexts.Explorer,
        ["explorerViewletFocus"] = CommandContexts.Explorer,
    };

    private static readonly JsonDocumentOptions Options = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    public static Result<ExternalKeymap> Read(string json, string source)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, Options);
        }
        catch (JsonException exception)
        {
            return Error.Validation($"keybindings.json inválido: {exception.Message}", "keymap_import_invalid");
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                return Error.Validation("keybindings.json deve ser uma lista de atalhos.", "keymap_import_invalid");

            var shortcuts = new List<ExternalShortcut>();
            var ignored = new List<string>();
            var isMacOS = false;
            foreach (var entry in document.RootElement.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object
                    || !entry.TryGetProperty("key", out var keyElement) || keyElement.ValueKind != JsonValueKind.String
                    || !entry.TryGetProperty("command", out var commandElement) || commandElement.ValueKind != JsonValueKind.String)
                {
                    ignored.Add($"Entrada sem key ou command: {entry.GetRawText()}");
                    continue;
                }

                var command = commandElement.GetString()!;
                var key = Key(keyElement.GetString()!);
                isMacOS |= key.Contains("Cmd", StringComparison.Ordinal);
                var when = entry.TryGetProperty("when", out var whenElement) && whenElement.ValueKind == JsonValueKind.String ? whenElement.GetString() : null;
                var change = command.StartsWith('-') ? ShortcutChange.Remove : ShortcutChange.Add;
                var action = command.TrimStart('-');
                shortcuts.Add(MapWhen(when) switch
                {
                    (true, var context) => new ExternalShortcut(action, key, change, context, UsesDefaultContext: when is null),
                    _ => new ExternalShortcut(action, key, change, UnmappedCondition: when),
                });
            }

            return new ExternalKeymap(source, "vscode", isMacOS, Actions, shortcuts, ignored);
        }
    }

    /// <summary><c>ctrl+k ctrl+s</c> → <c>Ctrl+K Ctrl+S</c>.</summary>
    internal static string Key(string text) => string.Join(
        ' ',
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(stroke =>
        {
            var tokens = stroke.Length > 1 && stroke.EndsWith("++", StringComparison.Ordinal)
                ? [.. stroke[..^2].Split('+'), "+"]
                : stroke.Split('+');
            var modifiers = tokens[..^1].Select(token => token.ToLowerInvariant() switch
            {
                "ctrl" => "Ctrl",
                "alt" => "Alt",
                "shift" => "Shift",
                "cmd" or "meta" or "win" => "Cmd",
                _ => token,
            });
            return ImportKeys.Stroke(modifiers, tokens[^1]);
        }));

    /// <summary>
    /// Só expressões com termos ligados por <c>&amp;&amp;</c>: o primeiro foco que temos vira o contexto
    /// (o resto, como <c>!editorReadonly</c>, não muda onde o atalho vale).
    /// </summary>
    private static (bool Mapped, string? Context) MapWhen(string? when)
    {
        if (string.IsNullOrWhiteSpace(when))
            return (true, null);

        if (when.Contains("||", StringComparison.Ordinal) || when.Contains('('))
            return (false, null);

        foreach (var term in when.Split("&&", StringSplitOptions.TrimEntries))
        {
            if (Contexts.TryGetValue(term, out var context))
                return (true, context);
        }

        return (false, null);
    }
}