using Avalonia.Input;

using Csharp.Editor.App.Features.Commands;

namespace Csharp.Editor.UnitTests.App.Features.Commands;

public sealed class KeyStrokeTests
{
    [Theory(DisplayName = "Deve traduzir Mod para Cmd no macOS e para Ctrl nos demais")]
    [InlineData(true, KeyModifiers.Meta)]
    [InlineData(false, KeyModifiers.Control)]
    [Trait("Category", "Success")]
    public void Parse_Mod_ShouldDependOnPlatform(bool isMacOS, KeyModifiers expected)
    {
        // Act
        var stroke = KeyStroke.Parse("Mod+Shift+O", isMacOS);

        // Assert
        stroke.IsSuccess.ShouldBeTrue();
        stroke.Value.ShouldBe(new KeyStroke(Key.O, expected | KeyModifiers.Shift));
    }

    [Theory(DisplayName = "Deve ler teclas especiais, dígitos e Ctrl literal")]
    [InlineData("Mod+,", Key.OemComma, KeyModifiers.Meta)]
    [InlineData("Ctrl+Space", Key.Space, KeyModifiers.Control)]
    [InlineData("F12", Key.F12, KeyModifiers.None)]
    [InlineData("Alt+1", Key.D1, KeyModifiers.Alt)]
    [InlineData("enter", Key.Enter, KeyModifiers.None)]
    [InlineData("Mod+Backspace", Key.Back, KeyModifiers.Meta)]
    [Trait("Category", "Success")]
    public void Parse_SpecialKeys_ShouldMapToAvaloniaKeys(string text, Key key, KeyModifiers modifiers)
    {
        // Act
        var stroke = KeyStroke.Parse(text, isMacOS: true);

        // Assert
        stroke.Value.ShouldBe(new KeyStroke(key, modifiers));
    }

    [Fact(DisplayName = "Deve ler acordes separados por espaço")]
    [Trait("Category", "Success")]
    public void ParseSequence_Chord_ShouldReturnAllStrokes()
    {
        // Act
        var strokes = KeyStroke.ParseSequence("Mod+K Mod+S", isMacOS: false);

        // Assert
        strokes.Value.ShouldBe([new KeyStroke(Key.K, KeyModifiers.Control), new KeyStroke(Key.S, KeyModifiers.Control)]);
    }

    [Theory(DisplayName = "Deve falhar com modificador ou tecla desconhecidos")]
    [InlineData("Hyper+K", "keymap_invalid_modifier")]
    [InlineData("Mod+Banana", "keymap_invalid_key")]
    [InlineData("", "keymap_empty_gesture")]
    [Trait("Category", "Failed")]
    public void ParseSequence_Invalid_ShouldFail(string text, string code)
    {
        // Act
        var strokes = KeyStroke.ParseSequence(text, isMacOS: false);

        // Assert
        strokes.IsFailure.ShouldBeTrue();
        strokes.Error.Code.ShouldBe(code);
    }

    [Theory(DisplayName = "Deve formatar o atalho no estilo de cada sistema")]
    [InlineData(true, "⇧⌘O")]
    [InlineData(false, "Ctrl+Shift+O")]
    [Trait("Category", "Success")]
    public void ToDisplayString_ShouldFollowPlatformConvention(bool isMacOS, string expected)
    {
        // Arrange
        var stroke = KeyStroke.Parse("Mod+Shift+O", isMacOS).Value;

        // Act
        var text = stroke.ToDisplayString(isMacOS);

        // Assert
        text.ShouldBe(expected);
    }
}