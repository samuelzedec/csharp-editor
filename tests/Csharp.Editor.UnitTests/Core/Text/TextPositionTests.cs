using Csharp.Editor.Core.Text;
using Csharp.Editor.UnitTests.Fakers.Core;

namespace Csharp.Editor.UnitTests.Core.Text;

public sealed class TextPositionTests
{
    [Theory(DisplayName = "Deve rejeitar linha ou coluna negativa")]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [Trait("Category", "Failed")]
    public void Constructor_NegativeValue_ShouldThrow(int line, int character)
    {
        // Act & Assert
        Should.Throw<ArgumentOutOfRangeException>(() => new TextPosition(line, character));
    }

    [Theory(DisplayName = "Deve comparar primeiro pela linha e depois pela coluna")]
    [InlineData(1, 9, 2, 0, -1)]
    [InlineData(3, 2, 3, 5, -1)]
    [InlineData(4, 4, 4, 4, 0)]
    [InlineData(5, 0, 4, 80, 1)]
    [Trait("Category", "Success")]
    public void CompareTo_Positions_ShouldOrderByLineThenCharacter(int line, int character, int otherLine, int otherCharacter, int expected)
    {
        // Arrange
        var position = new TextPosition(line, character);
        var other = new TextPosition(otherLine, otherCharacter);

        // Act
        var comparison = Math.Sign(position.CompareTo(other));

        // Assert
        comparison.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve exibir linha e coluna começando em um")]
    [Trait("Category", "Success")]
    public void ToString_Position_ShouldBeOneBased()
    {
        // Arrange
        var position = TextPositionFaker.Generate();

        // Act
        var text = position.ToString();

        // Assert
        text.ShouldBe($"{position.Line + 1}:{position.Character + 1}");
    }
}
