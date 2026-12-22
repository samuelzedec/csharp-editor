using Csharp.Editor.App.Features.Database;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;
using Csharp.Editor.Core.Language;
using Csharp.Editor.Protocol.Data;
using Csharp.Editor.UnitTests.Fakers.Core;

using NSubstitute;

namespace Csharp.Editor.UnitTests.App.Features.Database;

public sealed class SqlCompletionTests
{
    private readonly IDataClient _client = Substitute.For<IDataClient>();
    private readonly SqlCatalog _catalog;

    private static readonly TableDetails Customer = new(
        new SchemaObject("loja", "cliente", ObjectKind.Table),
        null,
        10,
        [
            new TableColumn(1, "id", "integer", false, null, null, true),
            new TableColumn(2, "nome", "text", false, null, "nome completo", false),
            new TableColumn(3, "cidade_id", "integer", true, null, null, false),
        ],
        [],
        [new ForeignKey("cliente_cidade_fk", "loja", "cliente", ["cidade_id"], "loja", "cidade", ["id"], "NO ACTION")],
        []);

    private static readonly TableDetails City = new(
        new SchemaObject("loja", "cidade", ObjectKind.Table),
        null,
        8,
        [new TableColumn(1, "id", "integer", false, null, null, true), new TableColumn(2, "uf", "text", false, null, null, false)],
        [],
        [],
        [new ForeignKey("cliente_cidade_fk", "loja", "cliente", ["cidade_id"], "loja", "cidade", ["id"], "NO ACTION")]);

    public SqlCompletionTests()
    {
        var connection = new OpenConnection(ConnectionProfileFaker.Of(DatabaseKind.PostgreSql).Generate(), "c1", OpenResultFaker.PostgreSql, "loja");
        _catalog = new SqlCatalog(_client, connection);
        _client.SchemasAsync("c1", Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<IReadOnlyList<string>>>(new List<string> { "loja", "public" }));
        _client.ObjectsAsync("c1", "loja", null, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<IReadOnlyList<SchemaObject>>>(new List<SchemaObject>
        {
            new("loja", "cidade", ObjectKind.Table),
            new("loja", "cliente", ObjectKind.Table),
            new("loja", "total_do_cliente", ObjectKind.Function),
        }));
        _client.TableAsync("c1", "loja", "cliente", Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<TableDetails>>(Customer));
        _client.TableAsync("c1", "loja", "cidade", Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<TableDetails>>(City));
    }

    private Task<CompletionList> CompleteAsync(string sql, int? offset = null, bool explicitRequest = false) =>
        SqlCompletion.CompleteAsync(sql, offset ?? sql.Length, explicitRequest, _catalog, TestContext.Current.CancellationToken);

    [Fact(DisplayName = "Deve sugerir só tabelas e schemas depois do FROM, sem palavras-chave")]
    [Trait("Category", "Success")]
    public async Task CompleteAsync_AfterFrom_ShouldOfferTablesAndSchemas()
    {
        // Act
        var list = await CompleteAsync("select * from c");

        // Assert
        list.Items.Select(item => item.Label).ShouldBe(["cidade", "cliente", "loja", "public"]);
        list.Items.ShouldAllBe(item => item.Kind != CompletionKind.Keyword);
    }

    [Fact(DisplayName = "Deve sugerir as colunas da tabela pelo apelido depois do ponto")]
    [Trait("Category", "Success")]
    public async Task CompleteAsync_AfterAliasDot_ShouldOfferColumns()
    {
        // Arrange
        const string sql = "select c. from cliente c";

        // Act
        var list = await CompleteAsync(sql, "select c.".Length);

        // Assert
        list.Items.Select(item => item.Label).ShouldBe(["id", "nome", "cidade_id"]);
        list.Items[1].Detail.ShouldBe("text");
    }

    [Fact(DisplayName = "Deve sugerir os objetos do schema depois de schema.")]
    [Trait("Category", "Success")]
    public async Task CompleteAsync_AfterSchemaDot_ShouldOfferObjects()
    {
        // Act
        var list = await CompleteAsync("select * from loja.");

        // Assert
        list.Items.Select(item => item.Label).ShouldBe(["cidade", "cliente", "total_do_cliente"]);
    }

    [Fact(DisplayName = "Deve sugerir a condição do JOIN pela chave estrangeira, primeiro da lista, na caixa do ON")]
    [Trait("Category", "Success")]
    public async Task CompleteAsync_AfterJoinOn_ShouldOfferForeignKeyCondition()
    {
        // Act
        var list = await CompleteAsync("SELECT * FROM cliente c JOIN cidade ci ON ");

        // Assert
        list.Items[0].Label.ShouldBe("C.CIDADE_ID = CI.ID");
        list.Items[0].Kind.ShouldBe(CompletionKind.Snippet);
    }

    [Fact(DisplayName = "Deve sugerir colunas das tabelas da instrução, apelidos e palavras-chave num nome solto")]
    [Trait("Category", "Success")]
    public async Task CompleteAsync_BareName_ShouldOfferColumnsAliasesAndKeywords()
    {
        // Arrange
        const string sql = "select n from cliente c";

        // Act
        var list = await CompleteAsync(sql, "select n".Length);

        // Assert
        list.Items.Take(4).Select(item => item.Label).ShouldBe(["id", "nome", "cidade_id", "c"]);
        list.Items.ShouldContain(item => item.Label == "NOT" && item.Kind == CompletionKind.Keyword && item.InsertText == "not");
    }

    [Fact(DisplayName = "Não deve sugerir nada num nome vazio sem pedido explícito")]
    [Trait("Category", "Failed")]
    public async Task CompleteAsync_EmptyNameNotExplicit_ShouldBeEmpty()
    {
        // Act
        var list = await CompleteAsync("select ");

        // Assert
        list.Items.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve ler o catálogo uma vez só e guardar entre os pedidos")]
    [Trait("Category", "Success")]
    public async Task CompleteAsync_TwoRequests_ShouldReadCatalogOnce()
    {
        // Act
        await CompleteAsync("select * from c");
        await CompleteAsync("select * from cl");

        // Assert
        await _client.Received(1).ObjectsAsync("c1", "loja", null, Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Não deve guardar uma leitura que falhou, para a próxima tentar de novo")]
    [Trait("Category", "Failed")]
    public async Task CompleteAsync_FailedRead_ShouldNotBeCached()
    {
        // Arrange
        _client.SchemasAsync("c1", Arg.Any<CancellationToken>()).Returns(
            Task.FromResult<Result<IReadOnlyList<string>>>(Error.Unavailable("fora do ar", DataCodes.QueryFailed)),
            Task.FromResult<Result<IReadOnlyList<string>>>(new List<string> { "loja" }));

        // Act
        await CompleteAsync("select * from c");
        var list = await CompleteAsync("select * from c");

        // Assert
        list.Items.ShouldContain(item => item.Label == "loja");
    }
}