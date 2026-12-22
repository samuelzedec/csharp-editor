using Csharp.Editor.Core.Data;

namespace Csharp.Editor.UnitTests.Core.Data;

public sealed class SqlContextTests
{
    [Fact(DisplayName = "Deve separar strings, q-quote do Oracle, comentários e nomes entre aspas")]
    [Trait("Category", "Success")]
    public void Tokenize_MixedSql_ShouldKeepLiteralsWhole()
    {
        // Arrange
        const string sql = "select 'it''s', q'[a ; b]', \"Nome Longo\" -- fim\nfrom t";

        // Act
        var tokens = SqlContext.Tokenize(sql);

        // Assert
        tokens.Select(token => token.Kind).ShouldBe(
        [
            SqlTokenKind.Word, SqlTokenKind.String, SqlTokenKind.Symbol, SqlTokenKind.String, SqlTokenKind.Symbol,
            SqlTokenKind.Quoted, SqlTokenKind.Comment, SqlTokenKind.Word, SqlTokenKind.Word,
        ]);
        tokens[3].Text.ShouldBe("q'[a ; b]'");
    }

    [Theory(DisplayName = "Deve guardar o nome sem aspas na caixa do banco e o entre aspas como escrito")]
    [Trait("Category", "Success")]
    [InlineData(DatabaseKind.Oracle, "cliente", "CLIENTE")]
    [InlineData(DatabaseKind.PostgreSql, "Cliente", "cliente")]
    [InlineData(DatabaseKind.PostgreSql, "\"Cliente\"", "Cliente")]
    public void StoredName_ByKind_ShouldFoldUnquotedNames(DatabaseKind kind, string text, string expected)
    {
        // Arrange
        var token = SqlContext.Tokenize(text)[0];

        // Act
        var name = SqlContext.StoredName(token, kind);

        // Assert
        name.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve achar as tabelas do FROM com vírgula, do JOIN e os apelidos, sem tomar palavra-chave por apelido")]
    [Trait("Category", "Success")]
    public void TableReferences_FromAndJoin_ShouldReadOwnersAndAliases()
    {
        // Arrange
        var tokens = SqlContext.Tokenize("select * from loja.cliente c, pedido as p join cidade ci on ci.id = c.cidade_id where 1 = 1");

        // Act
        var references = SqlContext.TableReferences(tokens, DatabaseKind.PostgreSql);

        // Assert
        references.ShouldBe(
        [
            new TableReference("loja", "cliente", "c"),
            new TableReference(null, "pedido", "p"),
            new TableReference(null, "cidade", "ci"),
        ]);
    }

    [Fact(DisplayName = "Deve olhar só a instrução do cursor, entre os ponto e vírgula")]
    [Trait("Category", "Success")]
    public void StatementTokens_TwoStatements_ShouldKeepTheOneAtCursor()
    {
        // Arrange
        const string sql = "select * from a; select * from b";
        var tokens = SqlContext.Tokenize(sql);

        // Act
        var statement = SqlContext.StatementTokens(tokens, sql.Length);

        // Assert
        SqlContext.TableReferences(statement, DatabaseKind.PostgreSql).ShouldHaveSingleItem().Name.ShouldBe("b");
    }

    [Fact(DisplayName = "Deve achar a tabela juntada logo antes do ON, para sugerir a condição")]
    [Trait("Category", "Success")]
    public void JoinedBefore_AfterOn_ShouldReturnJoinedTable()
    {
        // Arrange
        const string sql = "select * from cliente c join loja.cidade ci on ";
        var tokens = SqlContext.Tokenize(sql);

        // Act
        var joined = SqlContext.JoinedBefore(tokens, sql.Length, DatabaseKind.PostgreSql);

        // Assert
        joined.ShouldBe(new TableReference("loja", "cidade", "ci"));
    }

    [Fact(DisplayName = "Não deve achar tabela juntada quando o cursor não vem logo depois do ON")]
    [Trait("Category", "Failed")]
    public void JoinedBefore_AfterWhere_ShouldReturnNull()
    {
        // Arrange
        const string sql = "select * from cliente c join cidade ci on ci.id = c.cidade_id where ";
        var tokens = SqlContext.Tokenize(sql);

        // Act
        var joined = SqlContext.JoinedBefore(tokens, sql.Length, DatabaseKind.PostgreSql);

        // Assert
        joined.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve ler o caminho antes do ponto como membro, com o nome parcial digitado")]
    [Trait("Category", "Success")]
    public void Scope_AfterAliasDot_ShouldBeMember()
    {
        // Arrange
        const string sql = "select c.no from cliente c";
        var cursor = "select c.no".Length;

        // Act
        var scope = SqlContext.Scope(SqlContext.Tokenize(sql), cursor, DatabaseKind.PostgreSql);

        // Assert
        scope.ShouldNotBeNull();
        scope.Path.ShouldBe(["c"]);
        scope.Typed.ShouldBe("no");
        scope.From.ShouldBe("select c.".Length);
    }

    [Theory(DisplayName = "Deve esperar só tabela depois de FROM, JOIN e da vírgula do FROM")]
    [Trait("Category", "Success")]
    [InlineData("select * from cl", true)]
    [InlineData("select * from a, cl", true)]
    [InlineData("select * from a join cl", true)]
    [InlineData("select id, cl", false)]
    public void Scope_AfterTableKeyword_ShouldExpectTable(string sql, bool tablesOnly)
    {
        // Act
        var scope = SqlContext.Scope(SqlContext.Tokenize(sql), sql.Length, DatabaseKind.PostgreSql);

        // Assert
        scope.ShouldNotBeNull();
        scope.TablesOnly.ShouldBe(tablesOnly);
        scope.Typed.ShouldBe("cl");
    }

    [Theory(DisplayName = "Não deve completar dentro de string nem de comentário")]
    [Trait("Category", "Failed")]
    [InlineData("select 'abc")]
    [InlineData("select 1 -- cli")]
    public void Scope_InsideLiteral_ShouldReturnNull(string sql)
    {
        // Act
        var scope = SqlContext.Scope(SqlContext.Tokenize(sql), sql.Length, DatabaseKind.PostgreSql);

        // Assert
        scope.ShouldBeNull();
    }

    [Theory(DisplayName = "Deve inserir na caixa digitada e pôr aspas quando o nome precisa")]
    [Trait("Category", "Success")]
    [InlineData("CLIENTE", "cli", DatabaseKind.Oracle, "cliente")]
    [InlineData("CLIENTE", "Cli", DatabaseKind.Oracle, "CLIENTE")]
    [InlineData("Nome Longo", "no", DatabaseKind.Oracle, "\"Nome Longo\"")]
    [InlineData("cliente", "CLI", DatabaseKind.PostgreSql, "CLIENTE")]
    [InlineData("cliente", "", DatabaseKind.PostgreSql, "cliente")]
    [InlineData("Cliente", "cli", DatabaseKind.PostgreSql, "\"Cliente\"")]
    public void Insertion_ByCaseAndKind_ShouldFollowTypedText(string name, string typed, DatabaseKind kind, string expected)
    {
        // Act
        var text = SqlContext.Insertion(name, typed, kind);

        // Assert
        text.ShouldBe(expected);
    }
}