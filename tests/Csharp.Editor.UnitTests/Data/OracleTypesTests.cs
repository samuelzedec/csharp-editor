using Csharp.Editor.Core.Data;
using Csharp.Editor.Data.Engines.Oracle;

namespace Csharp.Editor.UnitTests.Data;

public sealed class OracleTypesTests
{
    [Theory(DisplayName = "Deve dar a família de cada tipo do Oracle, do dicionário e do driver")]
    [Trait("Category", "Success")]
    [InlineData("NUMBER", ColumnType.Number)]
    [InlineData("Decimal", ColumnType.Number)]
    [InlineData("TIMESTAMP(6) WITH TIME ZONE", ColumnType.Date)]
    [InlineData("TimeStampTZ", ColumnType.Date)]
    [InlineData("VARCHAR2", ColumnType.Text)]
    [InlineData("Clob", ColumnType.Large)]
    [InlineData("LONG RAW", ColumnType.Binary)]
    [InlineData("INTERVAL DAY(2) TO SECOND(6)", ColumnType.Other)]
    public void KindOf_OracleType_ShouldReturnFamily(string dataType, ColumnType expected)
    {
        // Act
        var type = OracleTypes.KindOf(dataType);

        // Assert
        type.ShouldBe(expected);
    }

    [Theory(DisplayName = "Deve escrever o tipo do Oracle como no DDL")]
    [Trait("Category", "Success")]
    [InlineData("NUMBER", 22, 10, 2, null, 0, "NUMBER(10,2)")]
    [InlineData("NUMBER", 22, 10, 0, null, 0, "NUMBER(10)")]
    [InlineData("NUMBER", 22, null, 0, null, 0, "NUMBER(*,0)")]
    [InlineData("NUMBER", 22, null, null, null, 0, "NUMBER")]
    [InlineData("VARCHAR2", 160, null, null, "C", 40, "VARCHAR2(40 CHAR)")]
    [InlineData("VARCHAR2", 40, null, null, "B", 40, "VARCHAR2(40)")]
    [InlineData("NVARCHAR2", 80, null, null, "C", 40, "NVARCHAR2(40)")]
    [InlineData("DATE", 7, null, null, null, 0, "DATE")]
    public void Declared_OracleColumn_ShouldWriteDdlType(string dataType, int length, int? precision, int? scale, string? charUsed, int charLength, string expected)
    {
        // Act
        var declared = OracleTypes.Declared(dataType, length, precision, scale, charUsed, charLength);

        // Assert
        declared.ShouldBe(expected);
    }
}