using Avalonia.Input;

using Csharp.Editor.App.Features.Commands;

namespace Csharp.Editor.UnitTests.App.Features.Commands;

public sealed class KeyboardRouterTests
{
    [Theory(DisplayName = "Deve deixar Ctrl+letra para o programa no terminal e no Executar")]
    [Trait("Category", "Success")]
    [InlineData(CommandContexts.Terminal)]
    [InlineData(CommandContexts.Run)]
    public void BelongsToProgram_CtrlLetterInTerminal_ShouldBeTrue(string context)
    {
        // Act
        var reverseSearch = KeyboardRouter.BelongsToProgram(new KeyStroke(Key.R, KeyModifiers.Control), context);
        var endOfInput = KeyboardRouter.BelongsToProgram(new KeyStroke(Key.D, KeyModifiers.Control), context);

        // Assert
        reverseSearch.ShouldBeTrue();
        endOfInput.ShouldBeTrue();
    }

    [Theory(DisplayName = "Não deve reservar a tecla fora do terminal nem com Cmd, Alt ou tecla de função")]
    [Trait("Category", "Failed")]
    [InlineData(Key.R, KeyModifiers.Control, CommandContexts.Editor)]
    [InlineData(Key.R, KeyModifiers.Control, null)]
    [InlineData(Key.R, KeyModifiers.Meta, CommandContexts.Terminal)]
    [InlineData(Key.R, KeyModifiers.Control | KeyModifiers.Alt, CommandContexts.Terminal)]
    [InlineData(Key.F2, KeyModifiers.Control, CommandContexts.Run)]
    public void BelongsToProgram_Others_ShouldBeFalse(Key key, KeyModifiers modifiers, string? context)
    {
        // Act
        var reserved = KeyboardRouter.BelongsToProgram(new KeyStroke(key, modifiers), context);

        // Assert
        reserved.ShouldBeFalse();
    }
}