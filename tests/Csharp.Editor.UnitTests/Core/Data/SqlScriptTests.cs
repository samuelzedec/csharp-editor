using Csharp.Editor.Core.Data;

namespace Csharp.Editor.UnitTests.Core.Data;

public sealed class SqlScriptTests
{
    [Fact(DisplayName = "Deve separar instruções pelo ponto e vírgula fora de strings e sem os comentários do começo")]
    [Trait("Category", "Success")]
    public void Split_SemicolonsInsideLiterals_ShouldIgnoreThem()
    {
        // Arrange
        const string sql = "select ';' from a; -- fim; aqui\nselect \"x;y\" from b /* ; */;\n\nselect 3";

        // Act
        var statements = SqlScript.Split(sql, DatabaseKind.PostgreSql);

        // Assert
        statements.Select(statement => statement.Text).ShouldBe(["select ';' from a", "select \"x;y\" from b /* ; */", "select 3"]);
    }

    [Fact(DisplayName = "Deve manter o corpo com dólar do PostgreSQL numa instrução só")]
    [Trait("Category", "Success")]
    public void Split_DollarQuotedBody_ShouldKeepOneStatement()
    {
        // Arrange
        const string sql = "create function f() returns int as $body$ begin return 1; end; $body$ language plpgsql;\nselect f();";

        // Act
        var statements = SqlScript.Split(sql, DatabaseKind.PostgreSql);

        // Assert
        statements.Count.ShouldBe(2);
        statements[0].Text.ShouldEndWith("language plpgsql");
    }

    [Fact(DisplayName = "Deve ir até a barra quando o Oracle tiver bloco PL/SQL")]
    [Trait("Category", "Success")]
    public void Split_OraclePlSqlBlock_ShouldEndAtSlashLine()
    {
        // Arrange
        const string sql = "begin\n  dbms_output.put_line('a;b');\n  null;\nend;\n/\nselect 1 from dual;";

        // Act
        var statements = SqlScript.Split(sql, DatabaseKind.Oracle);

        // Assert
        statements.Select(statement => statement.Text).ShouldBe(["begin\n  dbms_output.put_line('a;b');\n  null;\nend;", "select 1 from dual"]);
    }

    [Fact(DisplayName = "Deve tratar o q-quote do Oracle como string")]
    [Trait("Category", "Success")]
    public void Split_OracleQuoteOperator_ShouldIgnoreSemicolonInside()
    {
        // Arrange
        const string sql = "select q'[a;b]' from dual; select 2 from dual";

        // Act
        var statements = SqlScript.Split(sql, DatabaseKind.Oracle);

        // Assert
        statements.Count.ShouldBe(2);
    }

    [Fact(DisplayName = "Deve achar a instrução onde está o cursor")]
    [Trait("Category", "Success")]
    public void At_CaretInsideSecondStatement_ShouldReturnIt()
    {
        // Arrange
        const string sql = "select 1;\nselect 2;\nselect 3;";

        // Act
        var statement = SqlScript.At(sql, sql.IndexOf('2', StringComparison.Ordinal), DatabaseKind.PostgreSql);

        // Assert
        statement.ShouldNotBeNull().Text.ShouldBe("select 2");
    }

    [Theory(DisplayName = "Deve classificar a instrução pelo que ela faz com o banco")]
    [Trait("Category", "Success")]
    [InlineData("select * from t", StatementKind.Read)]
    [InlineData("  -- comentário\n SELECT 1", StatementKind.Read)]
    [InlineData("with x as (select 1) select * from x", StatementKind.Read)]
    [InlineData("with x as (delete from t returning *) select * from x", StatementKind.Write)]
    [InlineData("select * from t for update", StatementKind.Write)]
    [InlineData("select 'delete from t' from dual", StatementKind.Read)]
    [InlineData("explain select * from t", StatementKind.Read)]
    [InlineData("explain analyze delete from t", StatementKind.Write)]
    [InlineData("update t set a = 1", StatementKind.Write)]
    [InlineData("begin p(); end;", StatementKind.Write)]
    [InlineData("call p()", StatementKind.Write)]
    [InlineData("commit", StatementKind.Transaction)]
    [InlineData("rollback", StatementKind.Transaction)]
    public void Classify_Statement_ShouldReturnKind(string sql, StatementKind expected)
    {
        // Act
        var kind = SqlScript.Classify(sql, DatabaseKind.PostgreSql);

        // Assert
        kind.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve tratar SELECT INTO do PostgreSQL como escrita")]
    [Trait("Category", "Success")]
    public void Classify_PostgreSqlSelectInto_ShouldBeWrite()
    {
        // Act
        var kind = SqlScript.Classify("select * into copia from t", DatabaseKind.PostgreSql);

        // Assert
        kind.ShouldBe(StatementKind.Write);
    }

    [Fact(DisplayName = "Deve apagar strings e comentários mantendo as posições")]
    [Trait("Category", "Success")]
    public void StripLiterals_TextWithLiterals_ShouldKeepLength()
    {
        // Arrange
        const string sql = "select '$1' from t where a = $2 -- $3";

        // Act
        var stripped = SqlScript.StripLiterals(sql, DatabaseKind.PostgreSql);

        // Assert
        stripped.Length.ShouldBe(sql.Length);
        stripped.ShouldNotContain("$1");
        stripped.ShouldContain("$2");
        stripped.ShouldNotContain("$3");
    }

    [Fact(DisplayName = "Deve recusar mais de uma instrução quando pedir só uma")]
    [Trait("Category", "Failed")]
    public void IsSingleStatement_TwoStatements_ShouldBeFalse()
    {
        // Act
        var single = SqlScript.IsSingleStatement("select 1; delete from t", DatabaseKind.PostgreSql);

        // Assert
        single.ShouldBeFalse();
    }
}