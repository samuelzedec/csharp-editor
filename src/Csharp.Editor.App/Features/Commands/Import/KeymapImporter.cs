using Avalonia.Input;

namespace Csharp.Editor.App.Features.Commands.Import;

/// <summary>Resultado de uma importação, mostrado antes de aplicar.</summary>
internal sealed record KeymapImportReport(
    string Source,
    string Preset,
    bool ConvertedCtrlToCmd,
    IReadOnlyList<string> Mapped,
    IReadOnlyList<string> Unmapped,
    IReadOnlyList<string> Ignored,
    IReadOnlyList<string> Reserved,
    IReadOnlyList<string> Conflicts,
    UserKeymapFile File);

/// <summary>Prévia da importação: como veio e, para keymap de Windows/Linux no macOS, com <c>Ctrl</c> virando <c>Cmd</c>.</summary>
internal sealed record KeymapImportPreview(KeymapImportReport Original, KeymapImportReport? Converted);

/// <summary>Converte um keymap de outra IDE em sobrescritas do usuário sobre o preset equivalente.</summary>
internal static class KeymapImporter
{
    private static readonly (KeyStroke Stroke, string? AllowedCommand)[] MacReserved =
    [
        (new KeyStroke(Key.Q, KeyModifiers.Meta), CommandIds.AppQuit),
        (new KeyStroke(Key.H, KeyModifiers.Meta), null),
        (new KeyStroke(Key.Tab, KeyModifiers.Meta), null),
        (new KeyStroke(Key.Space, KeyModifiers.Meta), null),
        (new KeyStroke(Key.Left, KeyModifiers.Control), null),
        (new KeyStroke(Key.Right, KeyModifiers.Control), null),
    ];

    public static KeymapImportPreview Preview(ExternalKeymap keymap, bool isMacOS) => new(
        Build(keymap, isMacOS, convertCtrlToCmd: false),
        isMacOS && !keymap.IsMacOS ? Build(keymap, isMacOS, convertCtrlToCmd: true) : null);

    public static KeymapImportReport Build(ExternalKeymap keymap, bool isMacOS, bool convertCtrlToCmd)
    {
        var problems = new List<string>();
        var preset = KeymapProvider.LoadPreset(keymap.Preset, isMacOS, problems).Value ?? [];
        var mapped = new List<string>();
        var unmapped = new List<string>();
        var ignored = new List<string>(keymap.Ignored);
        var reserved = new List<string>();
        var additions = new List<KeymapFileBinding>();
        var removals = new List<UserKeymapRemoval>();
        var replaced = new Dictionary<string, List<(string Key, IReadOnlyList<KeyStroke> Strokes, string? Context)>>(StringComparer.Ordinal);

        foreach (var shortcut in keymap.Shortcuts)
        {
            var label = shortcut.Key is null ? shortcut.Action : $"{shortcut.Action} ({shortcut.Key})";
            if (!keymap.Actions.TryGetValue(shortcut.Action, out var command))
            {
                unmapped.Add($"{label}: ação sem equivalente.");
                continue;
            }

            if (shortcut.UnmappedCondition is { } condition)
            {
                unmapped.Add($"{label}: condição \"{condition}\" sem equivalente.");
                continue;
            }

            var context = shortcut.UsesDefaultContext ? preset.FirstOrDefault(binding => binding.CommandId == command)?.Context : shortcut.Context;
            if (shortcut.Change == ShortcutChange.Replace && !replaced.ContainsKey(command))
                replaced[command] = [];

            if (shortcut.Key is null)
                continue;

            var key = convertCtrlToCmd ? ImportKeys.CtrlToCmd(shortcut.Key) : shortcut.Key;
            var parsed = KeyStroke.ParseSequence(key, isMacOS);
            if (parsed.IsFailure)
            {
                ignored.Add($"{label}: {parsed.Error.Message}");
                continue;
            }

            var strokes = parsed.Value;
            if (isMacOS && MacReserved.Any(item => strokes[0] == item.Stroke && item.AllowedCommand != command))
            {
                reserved.Add($"{key} ({command}): reservado pelo sistema.");
                continue;
            }

            var where = context is null ? string.Empty : $" ({context})";
            switch (shortcut.Change)
            {
                case ShortcutChange.Remove:
                    if (preset.Any(binding => binding.CommandId == command && binding.Strokes.SequenceEqual(strokes) && (shortcut.UsesDefaultContext || binding.Context == context)))
                    {
                        removals.Add(new UserKeymapRemoval(command, key, shortcut.UsesDefaultContext ? null : context));
                        mapped.Add($"Remove {key} de {command}{where}.");
                    }
                    else
                    {
                        ignored.Add($"{label}: o preset não tem esse atalho, nada a remover.");
                    }

                    break;
                case ShortcutChange.Replace:
                    replaced[command].Add((key, strokes, context));
                    mapped.Add($"{key} → {command}{where}");
                    break;
                default:
                    mapped.Add($"{key} → {command}{where}");
                    if (!preset.Any(binding => binding.CommandId == command && binding.Context == context && binding.Strokes.SequenceEqual(strokes)))
                        additions.Add(new KeymapFileBinding(key, command, context));
                    break;
            }
        }

        foreach (var (command, keys) in replaced)
        {
            var current = preset.Where(binding => binding.CommandId == command).Select(binding => Describe(binding.Strokes, binding.Context)).ToHashSet();
            var wanted = keys.Select(item => Describe(item.Strokes, item.Context)).ToHashSet();
            if (current.SetEquals(wanted))
                continue;

            if (keys.Count == 0)
                mapped.Add($"{command}: fica sem atalho.");

            if (current.Count > 0)
                removals.Add(new UserKeymapRemoval(command, null, null));

            additions.AddRange(keys.DistinctBy(item => Describe(item.Strokes, item.Context)).Select(item => new KeymapFileBinding(item.Key, command, item.Context)));
        }

        var file = new UserKeymapFile(keymap.Preset, additions, removals);
        var composeProblems = new List<string>();
        Keymap.Compose(preset, file, isMacOS, _ => true, composeProblems);
        var conflicts = composeProblems.Where(problem => problem.StartsWith("Conflito", StringComparison.Ordinal)).ToList();
        ignored.AddRange(composeProblems.Except(conflicts));

        return new KeymapImportReport(keymap.Source, keymap.Preset, convertCtrlToCmd, mapped, unmapped, ignored, reserved, conflicts, file);
    }

    private static string Describe(IReadOnlyList<KeyStroke> strokes, string? context) => $"{string.Join(' ', strokes)}|{context}";
}