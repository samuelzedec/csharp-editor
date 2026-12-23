using Csharp.Editor.Core.Common;

namespace Csharp.Editor.App.Features.Commands.Import;

/// <summary>
/// Lê os atalhos de um <c>.vssettings</c> exportado do Visual Studio (<c>UserShortcuts</c>, com
/// <c>Shortcut</c> e <c>RemoveShortcut</c>). Nomes dos comandos conferidos em
/// learn.microsoft.com/visualstudio/ide/default-keyboard-shortcuts-in-visual-studio (2026-12-22).
/// </summary>
internal static class VsSettingsKeymapReader
{
    public static readonly IReadOnlyDictionary<string, string> Actions = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["File.OpenProject"] = CommandIds.SolutionOpen,
        ["File.SaveSelectedItems"] = CommandIds.EditorSave,
        ["File.SaveAll"] = CommandIds.EditorSaveAll,
        ["File.Exit"] = CommandIds.AppQuit,
        ["Window.CloseDocumentWindow"] = CommandIds.EditorCloseTab,
        ["Edit.Undo"] = CommandIds.EditUndo,
        ["Edit.Redo"] = CommandIds.EditRedo,
        ["Edit.Cut"] = CommandIds.EditCut,
        ["Edit.Copy"] = CommandIds.EditCopy,
        ["Edit.Paste"] = CommandIds.EditPaste,
        ["Edit.GoToDefinition"] = CommandIds.EditorGoToDefinition,
        ["Edit.ToggleLineComment"] = CommandIds.EditorToggleComment,
        ["Edit.FormatDocument"] = CommandIds.CodeFormatDocument,
        ["Edit.FormatSelection"] = CommandIds.CodeFormatSelection,
        ["Edit.CompleteWord"] = CommandIds.EditorTriggerCompletion,
        ["View.ShowSmartTag"] = CommandIds.CodeQuickActions,
        ["Refactor.Rename"] = CommandIds.CodeRename,
        ["View.SolutionExplorer"] = CommandIds.ViewToggleExplorer,
        ["View.ErrorList"] = CommandIds.ViewToggleProblems,
        ["SolutionExplorer.SyncWithActiveDocument"] = CommandIds.ExplorerRevealActiveFile,
        ["TestExplorer.ShowTestExplorer"] = CommandIds.ViewToggleTests,
        ["TestExplorer.RunAllTests"] = CommandIds.TestsRunAll,
        ["TestExplorer.RunAllTestsInContext"] = CommandIds.TestsRunAtCursor,
        ["TestExplorer.RepeatLastRun"] = CommandIds.TestsRerunLast,
        ["Edit.GoToAll"] = CommandIds.SearchEverywhere,
        ["Window.QuickLaunch"] = CommandIds.CommandsPalette,
    };

    private static readonly Dictionary<string, string> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Bkspce"] = "Backspace",
        ["Ins"] = "Insert",
        ["PgUp"] = "PageUp",
        ["PgDn"] = "PageDown",
        ["Up Arrow"] = "Up",
        ["Down Arrow"] = "Down",
        ["Left Arrow"] = "Left",
        ["Right Arrow"] = "Right",
    };

    public static Result<ExternalKeymap> Read(string xml, string source)
    {
        var document = XmlFiles.Parse(xml, "O .vssettings");
        if (document.IsFailure)
            return document.Error;

        var shortcuts = new List<ExternalShortcut>();
        var ignored = new List<string>();
        var userShortcuts = document.Value.Descendants().Where(element => element.Name.LocalName == "UserShortcuts").ToList();
        if (userShortcuts.Count == 0)
            return Error.Validation("O .vssettings não tem atalhos (UserShortcuts).", "keymap_import_empty");

        foreach (var element in userShortcuts.SelectMany(list => list.Elements()))
        {
            var change = element.Name.LocalName switch
            {
                "Shortcut" => ShortcutChange.Add,
                "RemoveShortcut" => ShortcutChange.Remove,
                _ => (ShortcutChange?)null,
            };
            if (change is null)
                continue;

            if ((string?)element.Attribute("Command") is not { } command || string.IsNullOrWhiteSpace(element.Value))
            {
                ignored.Add($"Atalho sem comando ou tecla: {element}");
                continue;
            }

            var key = Key(element.Value.Trim());
            var scope = (string?)element.Attribute("Scope") ?? "Global";
            shortcuts.Add(scope switch
            {
                "Global" => new ExternalShortcut(command, key, change.Value),
                "Text Editor" => new ExternalShortcut(command, key, change.Value, CommandContexts.Editor, UsesDefaultContext: false),
                "Solution Explorer" => new ExternalShortcut(command, key, change.Value, CommandContexts.Explorer, UsesDefaultContext: false),
                _ => new ExternalShortcut(command, key, change.Value, UnmappedCondition: $"escopo {scope}"),
            });
        }

        return new ExternalKeymap(source, "visualstudio", IsMacOS: false, Actions, shortcuts, ignored);
    }

    /// <summary><c>Ctrl+K, Ctrl+D</c> → <c>Ctrl+K Ctrl+D</c>.</summary>
    internal static string Key(string text) => string.Join(
        ' ',
        text.Split(", ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(stroke =>
        {
            var tokens = stroke.Length > 1 && stroke.EndsWith("++", StringComparison.Ordinal)
                ? [.. stroke[..^2].Split('+'), "+"]
                : stroke.Split('+');
            var key = tokens[^1];
            return ImportKeys.Stroke(tokens[..^1], Keys.TryGetValue(key, out var alias) ? alias : key);
        }));
}