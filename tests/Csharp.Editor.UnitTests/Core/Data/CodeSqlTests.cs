using Csharp.Editor.Core.Data;

namespace Csharp.Editor.UnitTests.Core.Data;

public sealed class CodeSqlTests
{
    private static CodeString? At(string code, string marker) => CodeSql.At(code, code.IndexOf(marker, StringComparison.Ordinal));

    [Fact(DisplayName = "Deve decodificar a string comum sob o cursor, com escapes")]
    [Trait("Category", "Success")]
    public void At_RegularString_ShouldDecodeEscapes()
    {
        // Arrange
        const string code = """var sql = "select \"nome\"\n  from cliente where id = @id";""";

        // Act
        var found = At(code, "from");

        // Assert
        found.ShouldNotBeNull();
        found.Text.ShouldBe("select \"nome\"\n  from cliente where id = @id");
        code[found.Start].ShouldBe('"');
        found.End.ShouldBe(code.Length - 1);
    }

    [Fact(DisplayName = "Deve ler a string verbatim com aspas dobradas e várias linhas")]
    [Trait("Category", "Success")]
    public void At_VerbatimString_ShouldKeepLinesAndQuotes()
    {
        // Arrange
        const string code = "Query(@\"\n  select \"\"x\"\"\n  from t\", args);";

        // Act
        var found = At(code, "from");

        // Assert
        found!.Text.ShouldBe("\n  select \"x\"\n  from t");
        code[found.Start].ShouldBe('@');
    }

    [Fact(DisplayName = "Deve tirar da raw string a primeira quebra, a última linha e o recuo dela")]
    [Trait("Category", "Success")]
    public void At_RawString_ShouldDedent()
    {
        // Arrange
        const string code = "Query(\n    \"\"\"\n    select id\n      from cliente\n    \"\"\");";

        // Act
        var found = At(code, "cliente");

        // Assert
        found!.Text.ShouldBe("select id\n  from cliente");
    }

    [Fact(DisplayName = "Deve trocar cada buraco da interpolação por um parâmetro")]
    [Trait("Category", "Success")]
    public void At_InterpolatedString_ShouldReplaceHolesWithParameters()
    {
        // Arrange
        const string code = """var sql = $"select * from t where a = {Value("}")} and b = {other} and c = '{{x}}'";""";

        // Act
        var found = At(code, "where");

        // Assert
        found!.Text.ShouldBe("select * from t where a = @p1 and b = @p2 and c = '{x}'");
    }

    [Fact(DisplayName = "Deve ler a raw string interpolada com dois cifrões, deixando chave simples como texto")]
    [Trait("Category", "Success")]
    public void At_RawInterpolatedString_ShouldUseDollarCount()
    {
        // Arrange
        const string code = "var sql = $$\"\"\"select '{json}' from t where id = {{id}}\"\"\";";

        // Act
        var found = At(code, "where");

        // Assert
        found!.Text.ShouldBe("select '{json}' from t where id = @p1");
    }

    [Theory(DisplayName = "Deve ignorar o que só parece string: comentário, caractere e código")]
    [Trait("Category", "Failed")]
    [InlineData("// \"select 1\"\nvar x = 1;", "select")]
    [InlineData("/* \"select 1\" */ var x = 1;", "select")]
    [InlineData("var c = '\"'; var select = 1;", "select = 1")]
    [InlineData("var a = \"x\"; var select = 2;", "select = 2")]
    public void At_OutsideString_ShouldReturnNull(string code, string marker)
    {
        // Act
        var found = At(code, marker);

        // Assert
        found.ShouldBeNull();
    }

    [Theory(DisplayName = "Deve reconhecer SQL pelo começo da instrução")]
    [Trait("Category", "Success")]
    [InlineData("select 1", true)]
    [InlineData("  -- busca\n  WITH x AS (select 1) select * from x", true)]
    [InlineData("update t set a = 1", true)]
    [InlineData("Olá, mundo", false)]
    [InlineData("selected", false)]
    [InlineData("", false)]
    public void IsSql_Text_ShouldDetectStatements(string text, bool expected)
    {
        // Act
        var isSql = CodeSql.IsSql(text);

        // Assert
        isSql.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve numerar os parâmetros no PostgreSQL, repetindo o número do mesmo nome")]
    [Trait("Category", "Success")]
    public void ForDatabase_PostgreSql_ShouldNumberParameters()
    {
        // Arrange
        const string sql = "select '@nao', x::int from t -- :nao\n where a = @id and b = :Nome and c = @ID";

        // Act
        var converted = CodeSql.ForDatabase(sql, DatabaseKind.PostgreSql);

        // Assert
        converted.ShouldBe("select '@nao', x::int from t -- :nao\n where a = $1 and b = $2 and c = $1");
    }

    [Fact(DisplayName = "Deve trocar @ por : no Oracle e deixar o dblink em paz")]
    [Trait("Category", "Success")]
    public void ForDatabase_Oracle_ShouldUseColonAndKeepDbLink()
    {
        // Arrange
        const string sql = "select * from cliente@remoto where id = @id and nome = :nome";

        // Act
        var converted = CodeSql.ForDatabase(sql, DatabaseKind.Oracle);

        // Assert
        converted.ShouldBe("select * from cliente@remoto where id = :id and nome = :nome");
    }
}