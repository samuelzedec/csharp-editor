using System.Text;

using Avalonia.Input;

using Csharp.Editor.App.Features.Commands;

namespace Csharp.Editor.UnitTests.App.Features.Commands;

public sealed class KeymapTests
{
    private static readonly KeyStroke Enter = new(Key.Enter, KeyModifiers.None);
    private static readonly KeyStroke CtrlK = new(Key.K, KeyModifiers.Control);
    private static readonly KeyStroke CtrlS = new(Key.S, KeyModifiers.Control);

    private static Keymap Load(string json, TimeProvider? time = null, List<string>? problems = null) =>
        Keymap.Load(new MemoryStream(Encoding.UTF8.GetBytes(json)), isMacOS: false, problems ?? [], time).Value!;

    [Fact(DisplayName = "Deve preferir o atalho do contexto atual ao atalho global")]
    [Trait("Category", "Success")]
    public void Resolve_ContextBinding_ShouldWinOverGlobal()
    {
        // Arrange
        var keymap = Load("""
            { "bindings": [
              { "key": "Enter", "command": "global.enter" },
              { "key": "Enter", "command": "explorer.activate", "when": "explorerFocus" }
            ] }
            """);

        // Act
        var inExplorer = keymap.Resolve(Enter, CommandContexts.Explorer, _ => true);
        var elsewhere = keymap.Resolve(Enter, CommandContexts.Editor, _ => true);

        // Assert
        inExplorer.CommandId.ShouldBe("explorer.activate");
        elsewhere.CommandId.ShouldBe("global.enter");
    }

    [Fact(DisplayName = "Não deve consumir a tecla quando o comando não estiver disponível")]
    [Trait("Category", "Failed")]
    public void Resolve_UnavailableCommand_ShouldReturnNone()
    {
        // Arrange
        var keymap = Load("""{ "bindings": [ { "key": "Enter", "command": "welcome.openSelected", "when": "welcome" } ] }""");

        // Act
        var resolution = keymap.Resolve(Enter, CommandContexts.Welcome, _ => false);

        // Assert
        resolution.ShouldBe(KeyResolution.None);
    }

    [Fact(DisplayName = "Deve aguardar a segunda tecla do acorde e então executar")]
    [Trait("Category", "Success")]
    public void Resolve_Chord_ShouldBePendingThenResolve()
    {
        // Arrange
        var keymap = Load("""{ "bindings": [ { "key": "Ctrl+K Ctrl+S", "command": "file.saveAll" } ] }""");

        // Act
        var first = keymap.Resolve(CtrlK, null, _ => true);
        var second = keymap.Resolve(CtrlS, null, _ => true);

        // Assert
        first.IsPending.ShouldBeTrue();
        second.CommandId.ShouldBe("file.saveAll");
    }

    [Fact(DisplayName = "Deve descartar o acorde quando a segunda tecla demorar demais")]
    [Trait("Category", "Failed")]
    public void Resolve_ChordTimeout_ShouldReset()
    {
        // Arrange
        var time = new ManualTimeProvider();
        var keymap = Load("""{ "bindings": [ { "key": "Ctrl+K Ctrl+S", "command": "file.saveAll" } ] }""", time);
        keymap.Resolve(CtrlK, null, _ => true);
        time.Advance(Keymap.ChordTimeout + TimeSpan.FromMilliseconds(1));

        // Act
        var resolution = keymap.Resolve(CtrlS, null, _ => true);

        // Assert
        resolution.ShouldBe(KeyResolution.None);
    }

    [Fact(DisplayName = "Deve ignorar atalhos inválidos e registrar o problema")]
    [Trait("Category", "Failed")]
    public void Load_InvalidBinding_ShouldSkipAndReport()
    {
        // Arrange
        var problems = new List<string>();

        // Act
        var keymap = Load("""
            { "bindings": [
              { "key": "Mod+Banana", "command": "x.y" },
              { "key": "F12", "command": "editor.goToDefinition" }
            ] }
            """, problems: problems);

        // Assert
        keymap.Bindings.Select(binding => binding.CommandId).ShouldBe(["editor.goToDefinition"]);
        problems.ShouldHaveSingleItem().ShouldContain("Banana");
    }

    [Fact(DisplayName = "Deve carregar o keymap padrão embutido sem atalhos inválidos")]
    [Trait("Category", "Success")]
    public void DefaultKeymap_Embedded_ShouldLoadCleanly()
    {
        // Arrange
        using var stream = typeof(KeymapProvider).Assembly.GetManifestResourceStream(KeymapProvider.DefaultResourceName)!;
        var problems = new List<string>();

        // Act
        var keymap = Keymap.Load(stream, isMacOS: true, problems);

        // Assert
        problems.ShouldBeEmpty();
        keymap.Value!.Resolve(new KeyStroke(Key.OemComma, KeyModifiers.Meta), null, _ => true).CommandId.ShouldBe(CommandIds.SettingsOpen);
        keymap.Value.Resolve(new KeyStroke(Key.T, KeyModifiers.Meta | KeyModifiers.Alt), null, _ => true).CommandId.ShouldBe(CommandIds.TerminalOpenExternal);
        keymap.Value.Resolve(new KeyStroke(Key.F12, KeyModifiers.None), CommandContexts.Editor, _ => true).CommandId.ShouldBe(CommandIds.EditorGoToDefinition);
    }

    [Fact(DisplayName = "Deve ter atalho para cada comando de testes, com Ctrl+Shift+R conforme o foco, sem repetir tecla no mesmo contexto")]
    [Trait("Category", "Success")]
    public void DefaultKeymap_TestCommands_ShouldHaveShortcuts()
    {
        // Arrange
        using var stream = typeof(KeymapProvider).Assembly.GetManifestResourceStream(KeymapProvider.DefaultResourceName)!;
        var keymap = Keymap.Load(stream, isMacOS: true, []).Value!;
        var ctrlShiftR = new KeyStroke(Key.R, KeyModifiers.Control | KeyModifiers.Shift);
        string[] commands = [CommandIds.TestsRunAll, CommandIds.TestsRunSelected, CommandIds.TestsRunFailed, CommandIds.TestsRunAtCursor, CommandIds.TestsRerunLast, CommandIds.TestsCancel, CommandIds.ViewToggleTests];

        // Act
        var strokes = commands.Select(id => keymap.GestureFor(id)).ToList();

        // Assert
        strokes.ShouldAllBe(stroke => stroke != null && stroke.Count == 1);
        strokes.Select(stroke => stroke![0]).Where(stroke => stroke != ctrlShiftR).Distinct().Count().ShouldBe(5);
        keymap.Resolve(ctrlShiftR, CommandContexts.Editor, _ => true).CommandId.ShouldBe(CommandIds.TestsRunAtCursor);
        keymap.Resolve(ctrlShiftR, CommandContexts.Tests, _ => true).CommandId.ShouldBe(CommandIds.TestsRunSelected);
        keymap.Resolve(ctrlShiftR, CommandContexts.Terminal, _ => true).CommandId.ShouldBeNull();
        keymap.Resolve(new KeyStroke(Key.D8, KeyModifiers.Meta), CommandContexts.Terminal, _ => true).CommandId.ShouldBe(CommandIds.ViewToggleTests);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _timestamp = 1;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _timestamp;

        public void Advance(TimeSpan by) => _timestamp += by.Ticks;
    }
}