using System.Xml.Linq;

using Csharp.Editor.Core.Common;

namespace Csharp.Editor.App.Features.Commands.Import;

/// <summary>
/// Lê keymaps do Rider/IntelliJ (<c>&lt;keymap parent&gt;</c> com <c>&lt;action id&gt;</c>). Cada arquivo
/// só traz as diferenças do pai; a cadeia de pais é seguida entre os keymaps do usuário até um
/// embutido, que define o preset e o sistema. Ids conferidos no <c>$default.xml</c> do
/// intellij-community (2026-12-22).
/// </summary>
internal static class JetBrainsKeymapReader
{
    public static readonly IReadOnlyDictionary<string, string> Actions = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["GotoDeclaration"] = CommandIds.EditorGoToDefinition,
        ["ShowSettings"] = CommandIds.SettingsOpen,
        ["ReformatCode"] = CommandIds.CodeFormatDocument,
        ["CommentByLineComment"] = CommandIds.EditorToggleComment,
        ["RenameElement"] = CommandIds.CodeRename,
        ["ShowIntentionActions"] = CommandIds.CodeQuickActions,
        ["SaveAll"] = CommandIds.EditorSaveAll,
        ["CloseContent"] = CommandIds.EditorCloseTab,
        ["$Undo"] = CommandIds.EditUndo,
        ["$Redo"] = CommandIds.EditRedo,
        ["$Cut"] = CommandIds.EditCut,
        ["$Copy"] = CommandIds.EditCopy,
        ["$Paste"] = CommandIds.EditPaste,
        ["CodeCompletion"] = CommandIds.EditorTriggerCompletion,
        ["ActivateProjectToolWindow"] = CommandIds.ViewToggleExplorer,
        ["ActivateProblemsViewToolWindow"] = CommandIds.ViewToggleProblems,
        ["ActivateTerminalToolWindow"] = CommandIds.ViewToggleTerminal,
        ["SelectIn"] = CommandIds.ExplorerRevealActiveFile,
        ["CopyPaths"] = CommandIds.ExplorerCopyPath,
        ["GotoAction"] = CommandIds.CommandsPalette,
        ["SearchEverywhere"] = CommandIds.SearchEverywhere,
        ["RecentFiles"] = CommandIds.FilesRecent,
    };

    private static readonly Dictionary<string, string> Keys = new(StringComparer.Ordinal)
    {
        ["ENTER"] = "Enter",
        ["ESCAPE"] = "Esc",
        ["SPACE"] = "Space",
        ["TAB"] = "Tab",
        ["BACK_SPACE"] = "Backspace",
        ["DELETE"] = "Delete",
        ["INSERT"] = "Insert",
        ["HOME"] = "Home",
        ["END"] = "End",
        ["PAGE_UP"] = "PageUp",
        ["PAGE_DOWN"] = "PageDown",
        ["UP"] = "Up",
        ["DOWN"] = "Down",
        ["LEFT"] = "Left",
        ["RIGHT"] = "Right",
        ["COMMA"] = ",",
        ["PERIOD"] = ".",
        ["SLASH"] = "/",
        ["SEMICOLON"] = ";",
        ["MINUS"] = "-",
        ["EQUALS"] = "=",
        ["OPEN_BRACKET"] = "[",
        ["CLOSE_BRACKET"] = "]",
        ["BACK_SLASH"] = "\\",
        ["BACK_QUOTE"] = "`",
    };

    /// <summary>
    /// Lê o keymap <paramref name="active"/> (ou, sem ele, o que nenhum outro tem como pai) entre
    /// <paramref name="files"/> (nome do arquivo → conteúdo).
    /// </summary>
    public static Result<ExternalKeymap> Read(IReadOnlyList<(string Name, string Xml)> files, string? active, string source)
    {
        var keymaps = new Dictionary<string, XElement>(StringComparer.Ordinal);
        foreach (var (name, xml) in files)
        {
            var document = XmlFiles.Parse(xml, name);
            if (document.IsFailure)
                return document.Error;

            if (document.Value.Root is { Name.LocalName: "keymap" } root && (string?)root.Attribute("name") is { } keymapName)
                keymaps[keymapName] = root;
        }

        if (keymaps.Count == 0)
            return Error.Validation("Nenhum keymap do Rider/IntelliJ encontrado.", "keymap_import_empty");

        var parents = keymaps.Values.Select(keymap => (string?)keymap.Attribute("parent")).ToHashSet();
        var start = active is not null && keymaps.ContainsKey(active)
            ? keymaps[active]
            : keymaps.Values.FirstOrDefault(keymap => !parents.Contains((string?)keymap.Attribute("name"))) ?? keymaps.Values.First();

        var chain = new List<XElement>();
        var builtIn = "$default";
        for (var current = start; current is not null;)
        {
            chain.Add(current);
            var parent = (string?)current.Attribute("parent");
            if (parent is null)
                break;

            if (!keymaps.TryGetValue(parent, out var next) || chain.Contains(next))
            {
                builtIn = parent;
                break;
            }

            current = next;
        }

        var actions = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var ignored = new List<string>();
        var usesMeta = false;
        foreach (var keymap in Enumerable.Reverse(chain))
        {
            foreach (var action in keymap.Elements().Where(element => element.Name.LocalName == "action"))
            {
                if ((string?)action.Attribute("id") is not { } id)
                    continue;

                var keys = new List<string>();
                foreach (var shortcut in action.Elements().Where(element => element.Name.LocalName == "keyboard-shortcut"))
                {
                    var first = (string?)shortcut.Attribute("first-keystroke");
                    if (first is null)
                        continue;

                    var second = (string?)shortcut.Attribute("second-keystroke");
                    usesMeta |= first.Contains("meta", StringComparison.Ordinal) || second?.Contains("meta", StringComparison.Ordinal) == true;
                    keys.Add(second is null ? Stroke(first) : $"{Stroke(first)} {Stroke(second)}");
                }

                actions[id] = keys;
            }
        }

        var shortcuts = actions
            .SelectMany(pair => pair.Value.Count == 0
                ? [new ExternalShortcut(pair.Key, null, ShortcutChange.Replace)]
                : pair.Value.Select(key => new ExternalShortcut(pair.Key, key, ShortcutChange.Replace)))
            .ToList();

        var isMacOS = usesMeta || IsMacKeymap(builtIn);
        return new ExternalKeymap(source, PresetOf(builtIn), isMacOS, Actions, shortcuts, ignored);
    }

    /// <summary>Keymap embutido → preset de partida.</summary>
    internal static string PresetOf(string builtIn) =>
        builtIn.Contains("VSCode", StringComparison.OrdinalIgnoreCase) ? "vscode"
        : builtIn.Contains("Visual Studio", StringComparison.OrdinalIgnoreCase) ? "visualstudio"
        : KeymapProvider.DefaultPreset;

    private static bool IsMacKeymap(string builtIn) =>
        builtIn.Contains("Mac OS X", StringComparison.OrdinalIgnoreCase)
        || builtIn.Contains("OSX", StringComparison.OrdinalIgnoreCase)
        || builtIn.Contains("macOS", StringComparison.OrdinalIgnoreCase);

    /// <summary><c>control alt L</c> → <c>Ctrl+Alt+L</c>; <c>meta</c> vira <c>Cmd</c>.</summary>
    internal static string Stroke(string keystroke)
    {
        var tokens = keystroke.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
            return keystroke;

        var modifiers = tokens[..^1].Select(token => token switch
        {
            "control" or "ctrl" => "Ctrl",
            "alt" => "Alt",
            "shift" => "Shift",
            "meta" => "Cmd",
            _ => token,
        });
        var key = tokens[^1];
        return ImportKeys.Stroke(modifiers, Keys.TryGetValue(key, out var alias) ? alias : key);
    }
}