using Csharp.Editor.App.Features.Claude;

namespace Csharp.Editor.UnitTests.App.Features.Claude;

public sealed class ShrinkingRowTests
{
    [Fact(DisplayName = "Não deve encolher nada quando os itens cabem")]
    [Trait("Category", "Success")]
    public void Cap_Fits_ShouldBeUnlimited()
    {
        // Act
        var cap = ShrinkingRow.Cap([100, 120], 220);

        // Assert
        cap.ShouldBe(double.PositiveInfinity);
    }

    [Theory(DisplayName = "Deve encolher primeiro os mais largos até tudo caber")]
    [Trait("Category", "Success")]
    [InlineData(new double[] { 60, 140 }, 160, 100)]
    [InlineData(new double[] { 108, 112 }, 124, 62)]
    [InlineData(new double[] { 40, 100, 100 }, 160, 60)]
    public void Cap_TooWide_ShouldLimitWidest(double[] widths, double room, double expected)
    {
        // Act
        var cap = ShrinkingRow.Cap(widths, room);

        // Assert
        cap.ShouldBe(expected);
        widths.Sum(width => Math.Min(width, cap)).ShouldBe(room);
    }

    [Fact(DisplayName = "Não deve dar largura negativa quando não há espaço")]
    [Trait("Category", "Failed")]
    public void Cap_NoRoom_ShouldBeZero()
    {
        // Act
        var cap = ShrinkingRow.Cap([80, 90], 0);

        // Assert
        cap.ShouldBe(0);
    }
}