using Csharp.Editor.Data.Engines;

namespace Csharp.Editor.UnitTests.Data;

public sealed class CellsTests
{
    [Fact(DisplayName = "Deve cortar texto longo e guardar o valor inteiro")]
    [Trait("Category", "Success")]
    public void Cut_LongText_ShouldKeepFullValue()
    {
        // Arrange
        var text = new string('x', 5000);

        // Act
        var cell = Cells.Cut(text, 4000);

        // Assert
        cell.Text!.Length.ShouldBe(4000);
        cell.Truncated.ShouldBeTrue();
        cell.FullLength.ShouldBe(5000);
        cell.Full.ShouldBe(text);
    }

    [Theory(DisplayName = "Deve formatar valores sem depender da cultura")]
    [Trait("Category", "Success")]
    [MemberData(nameof(Values))]
    public void Format_Value_ShouldUseInvariantText(object? value, string? expected)
    {
        // Act
        var cell = Cells.Format(value, 4000);

        // Assert
        cell.Text.ShouldBe(expected);
    }

    public static TheoryData<object?, string?> Values => new()
    {
        { null, null },
        { DBNull.Value, null },
        { 1234.5m, "1234.5" },
        { 0.1d, "0.1" },
        { true, "true" },
        { new DateOnly(2026, 10, 16), "2026-10-16" },
        { new DateTime(2026, 10, 16, 14, 30, 5), "2026-10-16 14:30:05" },
        { new byte[] { 0xCA, 0xFE }, "0xCAFE" },
        { new[] { 1, 2 }, "{1,2}" },
    };

    [Fact(DisplayName = "Deve mostrar a hora também à meia-noite, para a coluna de data e hora não misturar formatos")]
    [Trait("Category", "Success")]
    public void BugFix_MidnightTimestamp_ShouldKeepTime()
    {
        // Act
        var cell = Cells.Format(new DateTime(2026, 10, 16), 4000);

        // Assert
        cell.Text.ShouldBe("2026-10-16 00:00:00");
    }
}