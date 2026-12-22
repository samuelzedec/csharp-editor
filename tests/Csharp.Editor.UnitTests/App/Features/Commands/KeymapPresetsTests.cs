using System.Reflection;

using Avalonia.Input;

using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Settings;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Persistence;

using Microsoft.Extensions.Logging.Abstractions;

using KeyBinding = Csharp.Editor.App.Features.Commands.KeyBinding;

namespace Csharp.Editor.UnitTests.App.Features.Commands;

public sealed class KeymapPresetsTests : IDisposable
{
    private static readonly HashSet<string> KnownCommands = typeof(CommandIds)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (string)field.GetValue(null)!)
        .ToHashSet();

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"presets-{Guid.NewGuid():N}");

    public KeymapPresetsTests() => Directory.CreateDirectory(_root);

    public static TheoryData<string, bool> PresetsPerPlatform()
    {
        var data = new TheoryData<string, bool>();
        foreach (var preset in KeymapProvider.Presets)
        {
            data.Add(preset.Name, true);
            data.Add(preset.Name, false);
        }

        return data;
    }

    private static Keymap Preset(string name, bool isMacOS) => new(KeymapProvider.LoadPreset(name, isMacOS, []).Value!);

    private static string? Resolve(Keymap keymap, string? context, params KeyStroke[] strokes)
    {
        KeyResolution resolution = default;
        foreach (var stroke in strokes)
            resolution = keymap.Resolve(stroke, context, _ => true);

        return resolution.CommandId;
    }

    [Theory(DisplayName = "Deve carregar cada preset sem tecla inválida, só com comandos existentes e sem repetir tecla no mesmo contexto")]
    [Trait("Category", "Success")]
    [MemberData(nameof(PresetsPerPlatform))]
    public void LoadPreset_ShouldBeConsistent(string name, bool isMacOS)
    {
        // Arrange
        var problems = new List<string>();

        // Act
        var bindings = KeymapProvider.LoadPreset(name, isMacOS, problems).Value!;

        // Assert
        problems.ShouldBeEmpty();
        bindings.Select(binding => binding.CommandId).Where(id => !KnownCommands.Contains(id)).ShouldBeEmpty();
        bindings
            .GroupBy(binding => (Keys: string.Join(' ', binding.Strokes), binding.Context))
            .Where(group => group.Select(binding => binding.CommandId).Distinct().Count() > 1)
            .Select(group => group.Key)
            .ShouldBeEmpty();
    }

    [Theory(DisplayName = "Não deve ter conflito (mesma tecla no contexto ou começo de acorde) em nenhum preset")]
    [Trait("Category", "Success")]
    [MemberData(nameof(PresetsPerPlatform))]
    public void Presets_ShouldHaveNoConflicts(string name, bool isMacOS)
    {
        // Act
        var conflicts = Keymap.Conflicts(KeymapProvider.LoadPreset(name, isMacOS, []).Value!);

        // Assert
        conflicts.Select(pair => $"{pair.First.CommandId} × {pair.Second.CommandId}").ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve achar conflito de começo de acorde e ignorar global contra contexto específico")]
    [Trait("Category", "Failed")]
    public void ConflictFor_ShouldDetectChordPrefix()
    {
        // Arrange
        KeyBinding chord = new([new KeyStroke(Key.K, KeyModifiers.Control), new KeyStroke(Key.S, KeyModifiers.Control)], "a", null);
        KeyBinding prefix = new([new KeyStroke(Key.K, KeyModifiers.Control)], "b", CommandContexts.Editor);
        KeyBinding copy = new([new KeyStroke(Key.C, KeyModifiers.Control)], "c", null);
        KeyBinding terminalCopy = new([new KeyStroke(Key.C, KeyModifiers.Control)], "d", CommandContexts.Terminal);

        // Act
        var conflict = Keymap.ConflictFor(prefix, [chord, copy]);
        var conflicts = Keymap.Conflicts([chord, prefix, copy, terminalCopy]);

        // Assert
        conflict.ShouldBe(chord);
        conflicts.ShouldHaveSingleItem().ShouldBe((First: chord, Second: prefix), "o conflito é o acorde e o começo dele");
    }

    [Theory(DisplayName = "Deve escrever a tecla no formato do keymap.json e ler de volta a mesma tecla")]
    [Trait("Category", "Success")]
    [InlineData("Mod+Shift+O", true)]
    [InlineData("Mod+Shift+O", false)]
    [InlineData("Ctrl+Alt+\\", true)]
    [InlineData("Mod+K Mod+/", false)]
    [InlineData("Shift+F10", true)]
    [InlineData("Esc", false)]
    [InlineData("DoubleShift", true)]
    public void ToKeymapText_ShouldRoundTrip(string text, bool isMacOS)
    {
        // Arrange
        var strokes = KeyStroke.ParseSequence(text, isMacOS).Value!;

        // Act
        var written = KeyStroke.ToKeymapText(strokes, isMacOS);

        // Assert
        written.ShouldBe(text);
        KeyStroke.ParseSequence(written, isMacOS).Value.ShouldBe(strokes);
    }

    [Theory(DisplayName = "Deve escrever strings legíveis no keymap.json, escapando só o necessário")]
    [Trait("Category", "Success")]
    [InlineData("Mod+K Mod+D", "\"Mod+K Mod+D\"")]
    [InlineData("Ctrl+\\", "\"Ctrl+\\\\\"")]
    [InlineData("a\"b\n", "\"a\\\"b\\u000a\"")]
    public void Quote_ShouldEscapeOnlyWhatJsonNeeds(string value, string expected)
    {
        // Act
        var quoted = KeymapProvider.Quote(value);

        // Assert
        quoted.ShouldBe(expected);
        System.Text.Json.JsonDocument.Parse(quoted).RootElement.GetString().ShouldBe(value);
    }

    [Fact(DisplayName = "Deve usar as teclas do VS Code e do Visual Studio, inclusive acordes e a variante de macOS")]
    [Trait("Category", "Success")]
    public void Presets_ShouldMapDocumentedKeys()
    {
        // Arrange
        var vscodeMac = Preset("vscode", isMacOS: true);
        var vscodeWindows = Preset("vscode", isMacOS: false);
        var visualStudio = Preset("visualstudio", isMacOS: false);

        // Assert
        Resolve(vscodeMac, null, new KeyStroke(Key.OemComma, KeyModifiers.Meta)).ShouldBe(CommandIds.SettingsOpen);
        Resolve(vscodeMac, null, new KeyStroke(Key.W, KeyModifiers.Meta)).ShouldBe(CommandIds.EditorCloseTab);
        Resolve(vscodeWindows, null, new KeyStroke(Key.F4, KeyModifiers.Control)).ShouldBe(CommandIds.EditorCloseTab);
        Resolve(vscodeWindows, null, new KeyStroke(Key.M, KeyModifiers.Control | KeyModifiers.Shift)).ShouldBe(CommandIds.ViewToggleProblems);
        vscodeWindows.GestureFor(CommandIds.AppQuit).ShouldBeNull();
        Resolve(visualStudio, null, new KeyStroke(Key.R, KeyModifiers.Control), new KeyStroke(Key.A, KeyModifiers.None)).ShouldBe(CommandIds.TestsRunAll);
        Resolve(visualStudio, CommandContexts.Editor, new KeyStroke(Key.R, KeyModifiers.Control), new KeyStroke(Key.R, KeyModifiers.Control)).ShouldBe(CommandIds.CodeRename);
        Resolve(visualStudio, null, new KeyStroke(Key.OemPipe, KeyModifiers.Control), new KeyStroke(Key.E, KeyModifiers.None)).ShouldBe(CommandIds.ViewToggleProblems);
        Resolve(visualStudio, CommandContexts.Terminal, new KeyStroke(Key.C, KeyModifiers.Control)).ShouldBe(CommandIds.TerminalCopy);
    }

    [Fact(DisplayName = "Deve avisar quando um atalho do usuário pega a tecla de outro comando do preset")]
    [Trait("Category", "Failed")]
    public void Compose_UserBindingTakingPresetKey_ShouldReportConflict()
    {
        // Arrange
        var preset = KeymapProvider.LoadPreset("vscode", isMacOS: false, []).Value!;
        var user = new UserKeymapFile("vscode", [new KeymapFileBinding("Ctrl+Shift+M", CommandIds.ViewToggleTests, null)], null);
        var problems = new List<string>();

        // Act
        var keymap = Keymap.Compose(preset, user, isMacOS: false, _ => true, problems);

        // Assert
        problems.ShouldHaveSingleItem().ShouldContain(CommandIds.ViewToggleProblems);
        Resolve(keymap, null, new KeyStroke(Key.M, KeyModifiers.Control | KeyModifiers.Shift)).ShouldBe(CommandIds.ViewToggleTests);
    }

    [Theory(DisplayName = "Deve trocar o preset no texto do keymap sem perder comentários")]
    [Trait("Category", "Success")]
    [InlineData("// meus atalhos\n{ \"preset\": \"rider\", \"add\": [] }", "// meus atalhos\n{ \"preset\": \"vscode\", \"add\": [] }")]
    [InlineData("// { comentário\n{\n  \"add\": []\n}", "// { comentário\n{\n  \"preset\": \"vscode\",\n  \"add\": []\n}")]
    [InlineData("", "{ \"preset\": \"vscode\" }\n")]
    public void WithPreset_ShouldEditOnlyThePreset(string json, string expected)
    {
        // Act
        var edited = KeymapProvider.WithPreset(json, "vscode");

        // Assert
        edited.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve trocar o preset pelas configurações, gravando no keymap do usuário e valendo na hora")]
    [Trait("Category", "Success")]
    public async Task Settings_ChoosingPreset_ShouldSwitchKeymap()
    {
        // Arrange
        var paths = new AppPaths { UserDataDirectory = _root, LogsDirectory = _root };
        using var keymaps = new KeymapProvider(NullLogger<KeymapProvider>.Instance, paths);
        await keymaps.LoadAsync(TestContext.Current.CancellationToken);
        var settings = new SettingsViewModel(new SettingsService(new JsonFileStore(NullLogger<JsonFileStore>.Instance), paths), keymaps: keymaps);
        var initial = settings.SelectedKeymapPreset;

        // Act
        settings.SelectedKeymapPreset = settings.KeymapPresets.Single(preset => preset.Name == "visualstudio");
        await settings.Saving;
        using var reopened = new KeymapProvider(NullLogger<KeymapProvider>.Instance, paths);
        await reopened.LoadAsync(TestContext.Current.CancellationToken);

        // Assert
        initial.ShouldNotBeNull().Name.ShouldBe(KeymapProvider.DefaultPreset);
        keymaps.PresetName.ShouldBe("visualstudio");
        keymaps.Current.ShouldNotBeNull().GestureFor(CommandIds.ViewToggleTests)!.Count.ShouldBe(2);
        reopened.PresetName.ShouldBe("visualstudio");
        (await File.ReadAllTextAsync(keymaps.UserFilePath!, TestContext.Current.CancellationToken)).ShouldContain("// Atalhos do usuário");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}