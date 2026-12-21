using System.Text;

using Avalonia.Input;

using Csharp.Editor.App.Features.Commands;

namespace Csharp.Editor.UnitTests.App.Features.Commands;

/// <summary>No terminal, Ctrl+tecla pertence ao programa (Ctrl+C interrompe, Ctrl+W apaga palavra…).</summary>
public sealed class KeymapTerminalTests
{
    private static Keymap Load(bool isMacOS) => Keymap.Load(new MemoryStream(Encoding.UTF8.GetBytes("""
        { "bindings": [
          { "key": "Mod+C", "command": "terminal.copy", "when": "terminalFocus" },
          { "key": "Mod+C", "command": "edit.copy" },
          { "key": "Mod+W", "command": "editor.closeTab" },
          { "key": "Mod+Shift+O", "command": "solution.openFolder" },
          { "key": "Alt+F12", "command": "view.toggleTerminal" }
        ] }
        """)), isMacOS, []).Value!;

    [Fact(DisplayName = "Deve deixar Ctrl+W global para o shell quando o foco está no terminal")]
    [Trait("Category", "Success")]
    public void Resolve_GlobalControlKeyInTerminal_ShouldPassToProgram()
    {
        // Arrange
        var keymap = Load(isMacOS: false);
        var ctrlW = new KeyStroke(Key.W, KeyModifiers.Control);

        // Act
        var inTerminal = keymap.Resolve(ctrlW, CommandContexts.Terminal, _ => true);
        var inEditor = keymap.Resolve(ctrlW, CommandContexts.Editor, _ => true);

        // Assert
        inTerminal.ShouldBe(KeyResolution.None);
        inEditor.CommandId.ShouldBe("editor.closeTab");
    }

    [Fact(DisplayName = "Deve copiar com Ctrl+C só quando o comando do terminal estiver disponível, senão a tecla vai ao shell")]
    [Trait("Category", "Success")]
    public void Resolve_CtrlCInTerminal_ShouldDependOnSelection()
    {
        // Arrange
        var keymap = Load(isMacOS: false);
        var ctrlC = new KeyStroke(Key.C, KeyModifiers.Control);

        // Act
        var withSelection = keymap.Resolve(ctrlC, CommandContexts.Terminal, _ => true);
        var withoutSelection = keymap.Resolve(ctrlC, CommandContexts.Terminal, id => id != "terminal.copy");

        // Assert
        withSelection.CommandId.ShouldBe("terminal.copy");
        withoutSelection.ShouldBe(KeyResolution.None);
    }

    [Fact(DisplayName = "Deve manter no terminal os atalhos globais com Cmd, Shift ou Alt")]
    [Trait("Category", "Success")]
    public void Resolve_OtherGlobalShortcutsInTerminal_ShouldStillWork()
    {
        // Arrange
        var windows = Load(isMacOS: false);
        var mac = Load(isMacOS: true);

        // Act
        var ctrlShiftO = windows.Resolve(new KeyStroke(Key.O, KeyModifiers.Control | KeyModifiers.Shift), CommandContexts.Terminal, _ => true);
        var altF12 = windows.Resolve(new KeyStroke(Key.F12, KeyModifiers.Alt), CommandContexts.Terminal, _ => true);
        var cmdW = mac.Resolve(new KeyStroke(Key.W, KeyModifiers.Meta), CommandContexts.Terminal, _ => true);

        // Assert
        ctrlShiftO.CommandId.ShouldBe("solution.openFolder");
        altF12.CommandId.ShouldBe("view.toggleTerminal");
        cmdW.CommandId.ShouldBe("editor.closeTab");
    }
}