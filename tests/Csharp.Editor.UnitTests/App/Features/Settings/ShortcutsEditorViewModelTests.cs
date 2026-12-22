using Avalonia.Input;

using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Settings;
using Csharp.Editor.UnitTests.App.Features.Shell;

using Microsoft.Extensions.Logging.Abstractions;

using KeyBinding = Csharp.Editor.App.Features.Commands.KeyBinding;

namespace Csharp.Editor.UnitTests.App.Features.Settings;

public sealed class ShortcutsEditorViewModelTests : IDisposable
{
    private static readonly bool IsMacOS = OperatingSystem.IsMacOS();
    private static readonly KeyModifiers Mod = IsMacOS ? KeyModifiers.Meta : KeyModifiers.Control;

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"shortcuts-{Guid.NewGuid():N}");
    private readonly CommandRegistry _commands = new();

    public ShortcutsEditorViewModelTests()
    {
        Directory.CreateDirectory(_root);
        _commands.Register(CommandIds.CodeFormatDocument, "Formatar documento", _ => Task.CompletedTask);
        _commands.Register(CommandIds.ViewToggleTests, "Mostrar testes", _ => Task.CompletedTask);
        _commands.Register(CommandIds.EditorSave, "Salvar", _ => Task.CompletedTask);
        _commands.Register(CommandIds.TestsRunAll, "Rodar todos os testes", _ => Task.CompletedTask);
    }

    private string UserFile => Path.Combine(_root, KeymapProvider.UserFileName);

    private async Task<(KeymapProvider Keymaps, ShortcutsEditorViewModel Editor)> CreateAsync(string? userFile = null)
    {
        if (userFile is not null)
            await File.WriteAllTextAsync(UserFile, userFile, TestContext.Current.CancellationToken);

        var keymaps = new KeymapProvider(NullLogger<KeymapProvider>.Instance, UserFile, _commands, TimeSpan.FromMilliseconds(50));
        await keymaps.ReloadAsync(TestContext.Current.CancellationToken);
        return (keymaps, new ShortcutsEditorViewModel(keymaps, _commands, new ShellHarness.InlineDispatcher(), IsMacOS));
    }

    private static ShortcutRow Row(ShortcutsEditorViewModel editor, string commandId) => editor.Rows.Single(row => row.CommandId == commandId);

    [Fact(DisplayName = "Deve listar cada comando com título, atalhos do preset e contexto")]
    [Trait("Category", "Success")]
    public async Task Rows_ShouldListCommandsWithPresetShortcuts()
    {
        // Arrange
        var (keymaps, editor) = await CreateAsync();
        using var _ = keymaps;

        // Act
        var format = Row(editor, CommandIds.CodeFormatDocument);

        // Assert
        editor.Rows.Count.ShouldBe(4);
        format.Title.ShouldBe("Formatar documento");
        var entry = format.Entries.ShouldHaveSingleItem();
        entry.Origin.ShouldBe(ShortcutOrigin.Preset);
        entry.Binding.Context.ShouldBe(CommandContexts.Editor);
        entry.Text.ShouldEndWith("· Editor");
        format.IsCustomized.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve buscar por texto e pela tecla gravada")]
    [Trait("Category", "Success")]
    public async Task Search_ShouldFilterByTextAndStroke()
    {
        // Arrange
        var (keymaps, editor) = await CreateAsync();
        using var _ = keymaps;

        // Act
        editor.SearchText = "testes";
        var byText = editor.Rows.Select(row => row.CommandId).ToList();
        editor.SearchText = string.Empty;
        editor.RecordSearch(new KeyStroke(Key.S, Mod));
        var byStroke = editor.Rows.Select(row => row.CommandId).ToList();
        editor.ClearSearchStrokeCommand.Execute(null);

        // Assert
        byText.ShouldBe([CommandIds.ViewToggleTests, CommandIds.TestsRunAll], ignoreOrder: true);
        byStroke.ShouldBe([CommandIds.EditorSave]);
        editor.Rows.Count.ShouldBe(4);
    }

    [Fact(DisplayName = "Deve acrescentar um acorde, gravar no keymap do usuário e valer depois de reabrir")]
    [Trait("Category", "Success")]
    public async Task Add_Chord_ShouldPersist()
    {
        // Arrange
        var (keymaps, editor) = await CreateAsync();
        using var _ = keymaps;
        editor.SelectedRow = Row(editor, CommandIds.CodeFormatDocument);
        editor.IsChord = true;

        // Act
        editor.RecordNew(new KeyStroke(Key.K, Mod));
        editor.RecordNew(new KeyStroke(Key.D, Mod));
        await editor.AddCommand.ExecuteAsync(null);
        await editor.Saving;
        using var reopened = new KeymapProvider(NullLogger<KeymapProvider>.Instance, UserFile, _commands, TimeSpan.FromMilliseconds(50));
        await reopened.ReloadAsync(TestContext.Current.CancellationToken);

        // Assert
        var row = Row(editor, CommandIds.CodeFormatDocument);
        row.IsCustomized.ShouldBeTrue();
        row.Entries.Select(entry => entry.Origin).ShouldBe([ShortcutOrigin.User, ShortcutOrigin.Preset]);
        editor.SelectedRow.ShouldBe(row);
        (await File.ReadAllTextAsync(UserFile, TestContext.Current.CancellationToken)).ShouldContain("""{ "key": "Mod+K Mod+D", "command": "code.formatDocument", "when": "editorFocus" }""");
        reopened.Current.ShouldNotBeNull().GestureFor(CommandIds.CodeFormatDocument).ShouldBe([new KeyStroke(Key.K, Mod), new KeyStroke(Key.D, Mod)]);
    }

    [Fact(DisplayName = "Deve perguntar no conflito e não gravar nada ao cancelar")]
    [Trait("Category", "Failed")]
    public async Task Add_Conflict_ShouldAskAndCancel()
    {
        // Arrange
        var (keymaps, editor) = await CreateAsync();
        using var _ = keymaps;
        editor.SelectedRow = Row(editor, CommandIds.TestsRunAll);
        editor.NewContext = editor.Contexts[0];

        // Act
        editor.RecordNew(new KeyStroke(Key.S, Mod));
        await editor.AddCommand.ExecuteAsync(null);
        var conflict = editor.PendingConflict;
        editor.CancelConflictCommand.Execute(null);

        // Assert
        conflict.ShouldNotBeNull().ShouldContain("Salvar");
        editor.PendingConflict.ShouldBeNull();
        File.Exists(UserFile).ShouldBeFalse();
    }

    [Theory(DisplayName = "Deve manter os dois ou substituir o atalho do outro comando no conflito")]
    [Trait("Category", "Success")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Add_Conflict_ShouldKeepBothOrReplace(bool replace)
    {
        // Arrange
        var (keymaps, editor) = await CreateAsync();
        using var _ = keymaps;
        editor.SelectedRow = Row(editor, CommandIds.TestsRunAll);
        editor.NewContext = editor.Contexts[0];
        editor.RecordNew(new KeyStroke(Key.S, Mod));
        await editor.AddCommand.ExecuteAsync(null);

        // Act
        await (replace ? editor.ReplaceCommand : editor.KeepBothCommand).ExecuteAsync(null);
        await editor.Saving;

        // Assert
        var save = Row(editor, CommandIds.EditorSave);
        save.Entries.ShouldHaveSingleItem().Origin.ShouldBe(replace ? ShortcutOrigin.Removed : ShortcutOrigin.Preset);
        Row(editor, CommandIds.TestsRunAll).Entries.ShouldContain(entry => entry.Origin == ShortcutOrigin.User);
        Row(editor, CommandIds.TestsRunAll).HasConflict.ShouldBe(!replace);
    }

    [Fact(DisplayName = "Deve remover um atalho do preset, restaurá-lo e restaurar o comando inteiro")]
    [Trait("Category", "Success")]
    public async Task RemoveAndRestore_ShouldRoundTrip()
    {
        // Arrange
        var (keymaps, editor) = await CreateAsync();
        using var _ = keymaps;
        editor.SelectedRow = Row(editor, CommandIds.CodeFormatDocument);

        // Act
        await editor.RemoveCommand.ExecuteAsync(Row(editor, CommandIds.CodeFormatDocument).Entries[0]);
        await editor.Saving;
        var removed = Row(editor, CommandIds.CodeFormatDocument).Entries.ShouldHaveSingleItem();
        await editor.RestoreEntryCommand.ExecuteAsync(removed);
        await editor.Saving;
        var restored = Row(editor, CommandIds.CodeFormatDocument);
        editor.RecordNew(new KeyStroke(Key.F9, KeyModifiers.None));
        await editor.AddCommand.ExecuteAsync(null);
        await editor.Saving;
        await editor.RestorePresetCommand.ExecuteAsync(null);
        await editor.Saving;

        // Assert
        removed.Origin.ShouldBe(ShortcutOrigin.Removed);
        restored.Entries.ShouldHaveSingleItem().Origin.ShouldBe(ShortcutOrigin.Preset);
        Row(editor, CommandIds.CodeFormatDocument).IsCustomized.ShouldBeFalse();
        Row(editor, CommandIds.CodeFormatDocument).Entries.ShouldHaveSingleItem().Origin.ShouldBe(ShortcutOrigin.Preset);
    }

    [Fact(DisplayName = "Deve restaurar um atalho tirado por um remove sem tecla, mantendo os outros removidos")]
    [Trait("Category", "Success")]
    public void WithRestoredEntry_KeylessRemoval_ShouldKeepOtherRemovals()
    {
        // Arrange
        KeyBinding first = new([new KeyStroke(Key.F1, KeyModifiers.None)], "a", null);
        KeyBinding second = new([new KeyStroke(Key.F2, KeyModifiers.None)], "a", null);
        var file = new UserKeymapFile("rider", [], [new UserKeymapRemoval("a", null, null), new UserKeymapRemoval("b", null, null)]);

        // Act
        var restored = ShortcutsEditorViewModel.WithRestoredEntry(file, first, [first, second], IsMacOS);

        // Assert
        restored.Remove.ShouldBe([new UserKeymapRemoval("b", null, null), new UserKeymapRemoval("a", "F2", null)], ignoreOrder: true);
    }

    [Fact(DisplayName = "Deve manter os comentários do topo ao regravar o keymap do usuário")]
    [Trait("Category", "Success")]
    public async Task UpdateUserFile_ShouldKeepHeaderComments()
    {
        // Arrange
        var (keymaps, _) = await CreateAsync("// meus atalhos\n// de casa\n{ \"preset\": \"vscode\", \"add\": [ // some\n ] }");
        using var __ = keymaps;

        // Act
        await keymaps.UpdateUserFileAsync(file => file with { Remove = [new UserKeymapRemoval(CommandIds.EditorSave, null, null)] }, TestContext.Current.CancellationToken);

        // Assert
        var text = await File.ReadAllTextAsync(UserFile, TestContext.Current.CancellationToken);
        text.ShouldStartWith("// meus atalhos\n// de casa\n{\n  \"preset\": \"vscode\",");
        text.ShouldContain("""{ "command": "editor.save" }""");
        keymaps.PresetName.ShouldBe("vscode");
        keymaps.Current.ShouldNotBeNull().GestureFor(CommandIds.EditorSave).ShouldBeNull();
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}