using Csharp.Editor.Core.Data;
using Csharp.Editor.Data.Engines;
using Csharp.Editor.Data.Engines.Oracle;
using Csharp.Editor.Data.Engines.PostgreSql;

namespace Csharp.Editor.UnitTests.Data;

public sealed class SqlDialectTests
{
    private static readonly IReadOnlyList<TableColumn> Columns =
    [
        new(1, "ID", "NUMBER(10)", false, null, null, true),
        new(2, "NAME", "VARCHAR2(80)", true, null, null, false),
        new(3, "CREATED", "DATE", true, null, null, false),
    ];

    [Fact(DisplayName = "Deve montar a página do Oracle com filtro em bind, ordenação e uma linha a mais")]
    [Trait("Category", "Success")]
    public void TablePage_OracleWithFilterAndSort_ShouldBindValues()
    {
        // Arrange
        var query = new TableQuery("APP", "CUSTOMER", [new ColumnFilter("ID", FilterOperator.Greater, ["1.234,5"])], [new ColumnSort("NAME", Descending: true)]);

        // Act
        var built = new OracleDialect().TablePage(query, Columns, offset: 100, pageSize: 50);

        // Assert
        built.IsSuccess.ShouldBeTrue();
        built.Value!.Sql.ShouldBe("""SELECT * FROM "APP"."CUSTOMER" WHERE "ID" > :p0 ORDER BY "NAME" DESC OFFSET 100 ROWS FETCH NEXT 51 ROWS ONLY""");
        built.Value!.Parameters.ShouldHaveSingleItem().Value.ShouldBe(1234.5m);
    }

    [Fact(DisplayName = "Deve escapar curingas e ignorar caixa no filtro de texto do PostgreSQL")]
    [Trait("Category", "Success")]
    public void TablePage_PostgreSqlContainsIgnoringCase_ShouldEscapeWildcards()
    {
        // Arrange
        var query = new TableQuery("app", "customer", [new ColumnFilter("NAME", FilterOperator.Contains, ["50%_off"], IgnoreCase: true)], []);

        // Act
        var built = new PostgreSqlDialect().TablePage(query, [new(1, "NAME", "character varying(80)", true, null, null, false)], offset: 0, pageSize: 10);

        // Assert
        built.Value!.Sql.ShouldContain("""WHERE UPPER("NAME") LIKE UPPER(@p0) ESCAPE '\'""");
        built.Value!.Parameters.ShouldHaveSingleItem().Value.ShouldBe("%50\\%\\_off%");
    }

    [Fact(DisplayName = "Deve converter as datas do filtro de intervalo")]
    [Trait("Category", "Success")]
    public void TableCount_BetweenDates_ShouldBindTwoDates()
    {
        // Arrange
        var query = new TableQuery("APP", "CUSTOMER", [new ColumnFilter("CREATED", FilterOperator.Between, ["16/10/2026", "2026-12-01 14:30"])], []);

        // Act
        var built = new OracleDialect().TableCount(query, Columns);

        // Assert
        built.Value!.Sql.ShouldBe("""SELECT COUNT(*) FROM "APP"."CUSTOMER" WHERE "CREATED" BETWEEN :p0 AND :p1""");
        built.Value!.Parameters.Select(parameter => parameter.Value).ShouldBe([new DateTime(2026, 10, 16), new DateTime(2026, 12, 1, 14, 30, 0)]);
    }

    [Fact(DisplayName = "Deve montar IN e IS NULL juntos")]
    [Trait("Category", "Success")]
    public void TableCount_InAndIsNull_ShouldCombineConditions()
    {
        // Arrange
        var query = new TableQuery("APP", "CUSTOMER", [new ColumnFilter("ID", FilterOperator.In, ["1", "2"]), new ColumnFilter("NAME", FilterOperator.IsNull, [])], []);

        // Act
        var built = new OracleDialect().TableCount(query, Columns);

        // Assert
        built.Value!.Sql.ShouldEndWith("""WHERE "ID" IN (:p0, :p1) AND "NAME" IS NULL""");
    }

    [Fact(DisplayName = "Deve recusar coluna que não existe na tabela")]
    [Trait("Category", "Failed")]
    public void TablePage_UnknownColumn_ShouldFail()
    {
        // Arrange
        var query = new TableQuery("APP", "CUSTOMER", [], [new ColumnSort("\"; drop table x; --", Descending: false)]);

        // Act
        var built = new OracleDialect().TablePage(query, Columns, offset: 0, pageSize: 10);

        // Assert
        built.IsFailure.ShouldBeTrue();
        built.Error.Code.ShouldBe(DataCodes.InvalidRequest);
    }

    [Fact(DisplayName = "Deve recusar número inválido no filtro")]
    [Trait("Category", "Failed")]
    public void TablePage_InvalidNumber_ShouldFail()
    {
        // Arrange
        var query = new TableQuery("APP", "CUSTOMER", [new ColumnFilter("ID", FilterOperator.Equals, ["abc"])], []);

        // Act
        var built = new OracleDialect().TablePage(query, Columns, offset: 0, pageSize: 10);

        // Assert
        built.IsFailure.ShouldBeTrue();
        built.Error.Message.ShouldContain("abc");
    }

    [Fact(DisplayName = "Deve dobrar as aspas do identificador")]
    [Trait("Category", "Success")]
    public void Quote_IdentifierWithQuote_ShouldDoubleIt()
    {
        // Act
        var quoted = new PostgreSqlDialect().Quote("a\"b");

        // Assert
        quoted.ShouldBe("\"a\"\"b\"");
    }

    [Theory(DisplayName = "Deve dar a família de cada tipo do PostgreSQL")]
    [Trait("Category", "Success")]
    [InlineData("integer", ColumnType.Number)]
    [InlineData("numeric(10,2)", ColumnType.Number)]
    [InlineData("character varying(80)", ColumnType.Text)]
    [InlineData("timestamp without time zone", ColumnType.Date)]
    [InlineData("boolean", ColumnType.Boolean)]
    [InlineData("bytea", ColumnType.Binary)]
    [InlineData("jsonb", ColumnType.Large)]
    [InlineData("integer[]", ColumnType.Other)]
    public void TypeOf_PostgreSqlType_ShouldReturnFamily(string dataType, ColumnType expected)
    {
        // Act
        var type = new PostgreSqlDialect().TypeOf(dataType);

        // Assert
        type.ShouldBe(expected);
    }

    [Theory(DisplayName = "Deve aceitar números com vírgula ou ponto decimal")]
    [Trait("Category", "Success")]
    [InlineData("10", "10")]
    [InlineData("10.5", "10.5")]
    [InlineData("10,5", "10.5")]
    [InlineData("1.234,56", "1234.56")]
    public void Convert_Number_ShouldParse(string value, string expected)
    {
        // Act
        var converted = SqlDialect.Convert(value, ColumnType.Number, "ID");

        // Assert
        converted.Value.ShouldBe(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
    }
}