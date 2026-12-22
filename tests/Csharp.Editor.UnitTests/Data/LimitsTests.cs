using Csharp.Editor.Core.Data;
using Csharp.Editor.Data.Sessions;

namespace Csharp.Editor.UnitTests.Data;

public sealed class LimitsTests
{
    [Theory(DisplayName = "Deve limitar o tamanho da página")]
    [Trait("Category", "Success")]
    [InlineData(0, Limits.DefaultPageSize)]
    [InlineData(50, Limits.MinPageSize)]
    [InlineData(800, 800)]
    [InlineData(100_000, Limits.MaxPageSize)]
    public void PageSize_Requested_ShouldClamp(int requested, int expected)
    {
        // Act
        var size = Limits.PageSize(requested);

        // Assert
        size.ShouldBe(expected);
    }

    [Theory(DisplayName = "Deve mostrar menos de LOB e binário do que de texto comum na grade")]
    [Trait("Category", "Success")]
    [InlineData("text", ColumnType.Text, Limits.CellChars)]
    [InlineData("CLOB", ColumnType.Large, Limits.LargeChars)]
    [InlineData("bytea", ColumnType.Binary, Limits.BinaryChars)]
    [InlineData("BLOB", ColumnType.Large, Limits.BinaryChars)]
    public void CellCharsFor_Column_ShouldDependOnType(string dataType, ColumnType type, int expected)
    {
        // Act
        var chars = Limits.CellCharsFor(new ResultColumn("valor", dataType, type));

        // Assert
        chars.ShouldBe(expected);
    }
}