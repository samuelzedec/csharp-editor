using Csharp.Editor.Core.Text;

namespace Csharp.Editor.UnitTests.Core.Text;

public sealed class TextRangeTests
{
    [Fact(DisplayName = "Deve rejeitar intervalo cujo fim vem antes do início")]
    [Trait("Category", "Failed")]
    public void Constructor_EndBeforeStart_ShouldThrow()
    {
        // Arrange
        var start = new TextPosition(3, 5);
        var end = new TextPosition(3, 4);

        // Act & Assert
        Should.Throw<ArgumentException>(() => new TextRange(start, end));
    }

    [Theory(DisplayName = "Deve conter posições do início até antes do fim")]
    [InlineData(2, 4, true)]
    [InlineData(2, 9, true)]
    [InlineData(3, 0, true)]
    [InlineData(3, 2, false)]
    [InlineData(2, 3, false)]
    [Trait("Category", "Success")]
    public void Contains_Position_ShouldRespectHalfOpenRange(int line, int character, bool expected)
    {
        // Arrange
        var range = new TextRange(new TextPosition(2, 4), new TextPosition(3, 2));

        // Act
        var contains = range.Contains(new TextPosition(line, character));

        // Assert
        contains.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve conter a própria posição quando o intervalo for vazio")]
    [Trait("Category", "Success")]
    public void Contains_EmptyRangeAtSamePosition_ShouldBeTrue()
    {
        // Arrange
        var position = new TextPosition(7, 3);
        var range = new TextRange(position, position);

        // Act
        var contains = range.Contains(position);

        // Assert
        range.IsEmpty.ShouldBeTrue();
        contains.ShouldBeTrue();
    }
}
