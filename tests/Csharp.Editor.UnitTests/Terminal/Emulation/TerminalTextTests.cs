using Csharp.Editor.Terminal.Emulation;

namespace Csharp.Editor.UnitTests.Terminal.Emulation;

public sealed class TerminalTextTests
{
    [Fact(DisplayName = "Deve juntar a linha quebrada pela largura e separar as linhas reais ao copiar")]
    [Trait("Category", "Success")]
    public void GetText_WrappedAndHardLines_ShouldJoinOnlyWrapped()
    {
        // Arrange
        var terminal = new TerminalEmulator(5, 4);
        terminal.Feed("abcdefg\r\nxy");

        // Act
        var text = terminal.GetText(new TerminalPosition(0, 0), new TerminalPosition(2, 4));

        // Assert
        text.ShouldBe("abcdefg\nxy");
    }

    [Fact(DisplayName = "Deve aceitar a seleção de trás para frente e incluir as duas pontas")]
    [Trait("Category", "Success")]
    public void GetText_ReversedRange_ShouldNormalize()
    {
        // Arrange
        var terminal = new TerminalEmulator(10, 2);
        terminal.Feed("0123456789");

        // Act
        var text = terminal.GetText(new TerminalPosition(0, 6), new TerminalPosition(0, 2));

        // Assert
        text.ShouldBe("23456");
    }

    [Fact(DisplayName = "Deve copiar o caractere largo uma vez só")]
    [Trait("Category", "Success")]
    public void GetText_WideCharacter_ShouldNotDuplicate()
    {
        // Arrange
        var terminal = new TerminalEmulator(10, 2);
        terminal.Feed("a界b");

        // Act
        var text = terminal.GetText(new TerminalPosition(0, 0), new TerminalPosition(0, 9));

        // Assert
        text.ShouldBe("a界b");
    }
}