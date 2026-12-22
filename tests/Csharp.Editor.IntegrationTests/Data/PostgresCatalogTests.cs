using Csharp.Editor.Core.Data;
using Csharp.Editor.IntegrationTests.Fixtures;

namespace Csharp.Editor.IntegrationTests.Data;

[Collection(PostgresCollection.Name)]
public sealed class PostgresCatalogTests(PostgresFixture postgres)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(DisplayName = "Deve listar o schema de teste e os objetos de cada tipo")]
    [Trait("Category", "Success")]
    public async Task Objects_TestSchema_ShouldListEveryKind()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);

        // Act
        var schemas = await service.WithAsync(id, connection => connection.SchemasAsync(Token));
        var objects = await service.WithAsync(id, connection => connection.ObjectsAsync(postgres.Schema, null, Token));

        // Assert
        schemas.Value!.ShouldContain(postgres.Schema);
        objects.Value!.Select(item => (item.Name, item.Kind)).ShouldBe(
            [("active_customer", ObjectKind.View), ("customer", ObjectKind.Table), ("double_it", ObjectKind.Function), ("orders", ObjectKind.Table), ("orders_id_seq", ObjectKind.Sequence)],
            ignoreOrder: true);
    }

    [Fact(DisplayName = "Deve descrever a tabela com colunas, chave, índices e relações")]
    [Trait("Category", "Success")]
    public async Task Table_Customer_ShouldDescribeStructure()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);

        // Act
        var table = (await service.WithAsync(id, connection => connection.TableAsync(postgres.Schema, "customer", Token))).Value!;

        // Assert
        table.Comment.ShouldBe("Clientes");
        table.EstimatedRows.ShouldBe(1200);
        table.Columns.Select(column => column.Name).ShouldBe(["id", "name", "created", "active", "notes"]);
        table.Columns[0].IsPrimaryKey.ShouldBeTrue();
        table.Columns[1].DataType.ShouldBe("character varying(80)");
        table.Columns[1].IsNullable.ShouldBeFalse();
        table.Columns[3].Default.ShouldBe("true");
        table.Indexes.Select(index => index.Name).ShouldBe(["customer_name_ix", "customer_pkey"]);
        var incoming = table.Incoming.ShouldHaveSingleItem();
        incoming.Table.ShouldBe("orders");
        incoming.Columns.ShouldBe(["customer_id"]);
        incoming.ReferencedColumns.ShouldBe(["id"]);
        incoming.OnDelete.ShouldBe("CASCADE");
        table.Outgoing.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve recusar tabela que não existe")]
    [Trait("Category", "Failed")]
    public async Task Table_Missing_ShouldBeNotFound()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);

        // Act
        var table = await service.WithAsync(id, connection => connection.TableAsync(postgres.Schema, "nao_existe", Token));

        // Assert
        table.IsFailure.ShouldBeTrue();
    }

    [Theory(DisplayName = "Deve gerar o DDL de cada tipo de objeto")]
    [Trait("Category", "Success")]
    [InlineData("customer", ObjectKind.Table, "CREATE TABLE")]
    [InlineData("active_customer", ObjectKind.View, "CREATE OR REPLACE VIEW")]
    [InlineData("double_it", ObjectKind.Function, "CREATE OR REPLACE FUNCTION")]
    [InlineData("orders_id_seq", ObjectKind.Sequence, "CREATE SEQUENCE")]
    public async Task Ddl_Object_ShouldStartWithCreate(string name, ObjectKind kind, string expected)
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);

        // Act
        var ddl = await service.WithAsync(id, connection => connection.DdlAsync(new SchemaObject(postgres.Schema, name, kind), Token));

        // Assert
        ddl.Value.ShouldStartWith(expected);
    }

    [Fact(DisplayName = "Deve trazer no DDL da tabela a chave primária e o índice")]
    [Trait("Category", "Success")]
    public async Task Ddl_Table_ShouldIncludeConstraintsAndIndexes()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);

        // Act
        var ddl = (await service.WithAsync(id, connection => connection.DdlAsync(new SchemaObject(postgres.Schema, "customer", ObjectKind.Table), Token))).Value!;

        // Assert
        ddl.ShouldContain("\"name\" character varying(80) NOT NULL");
        ddl.ShouldContain("CONSTRAINT \"customer_pkey\" PRIMARY KEY (id)");
        ddl.ShouldContain("CREATE INDEX customer_name_ix");
    }

    [Fact(DisplayName = "Deve achar primeiro o objeto de nome igual na busca")]
    [Trait("Category", "Success")]
    public async Task Search_PartialName_ShouldRankExactFirst()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);

        // Act
        var found = await service.WithAsync(id, connection => connection.SearchAsync("customer", postgres.Schema, 10, Token));

        // Assert
        found.Value!.Select(item => item.Name).ShouldBe(["customer", "active_customer"]);
    }
}