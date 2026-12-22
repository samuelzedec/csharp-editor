using Csharp.Editor.Core.Data;
using Csharp.Editor.IntegrationTests.Fixtures;

namespace Csharp.Editor.IntegrationTests.Data;

[Collection(PostgresCollection.Name)]
public sealed class PostgresInspectTests(PostgresFixture postgres)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(DisplayName = "Deve devolver no máximo 50 linhas na consulta do Claude, sem guardar os valores inteiros")]
    [Trait("Category", "Success")]
    public async Task Inspect_LargeResult_ShouldCapRows()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);

        // Act
        var result = await service.WithAsync(id, connection => connection.InspectAsync("select id, name from customer order by id", 500, Token));

        // Assert
        result.Value.Page.Rows.Count.ShouldBe(50);
        result.Value.Page.HasMore.ShouldBeTrue();
        result.Value.Page.ValuesId.ShouldBeNull();
        result.Value.Columns.Select(column => column.Name).ShouldBe(["id", "name"]);
    }

    [Fact(DisplayName = "Deve recusar escrita na consulta do Claude e deixar o dado como estava")]
    [Trait("Category", "Failed")]
    public async Task Inspect_Update_ShouldRefuse()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);
        var before = await postgres.ScalarAsync($"select name from {postgres.Schema}.customer where id = 3");

        // Act
        var result = await service.WithAsync(id, connection => connection.InspectAsync("update customer set name = 'Alterado' where id = 3", 50, Token));
        var after = await postgres.ScalarAsync($"select name from {postgres.Schema}.customer where id = 3");

        // Assert
        result.Error!.Code.ShouldBe(DataCodes.WriteRefused);
        after.ShouldBe(before);
    }

    [Fact(DisplayName = "Deve barrar pela transação somente leitura a leitura que altera o banco")]
    [Trait("Category", "Failed")]
    public async Task Inspect_SelectWithSideEffect_ShouldFailInReadOnlyTransaction()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);
        await postgres.ScalarAsync($"create or replace function {postgres.Schema}.touch_customer() returns int language sql as $$ update {postgres.Schema}.customer set name = name where id = 1 returning 1 $$");

        // Act
        var result = await service.WithAsync(id, connection => connection.InspectAsync("select touch_customer()", 50, Token));
        var next = await service.WithAsync(id, connection => connection.InspectAsync("select id from customer where id = 1", 50, Token));
        await postgres.ScalarAsync($"drop function {postgres.Schema}.touch_customer()");

        // Assert
        result.Error!.Code.ShouldBe(DataCodes.WriteRefused);
        result.Error.Message.ShouldContain("read-only transaction");
        next.Value.Page.Rows.ShouldHaveSingleItem().ShouldBe(["1"]);
    }

    [Fact(DisplayName = "Deve recusar mais de uma instrução na consulta do Claude")]
    [Trait("Category", "Failed")]
    public async Task Inspect_TwoStatements_ShouldRefuse()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);

        // Act
        var result = await service.WithAsync(id, connection => connection.InspectAsync("select 1; select 2", 50, Token));

        // Assert
        result.Error!.Code.ShouldBe(DataCodes.InvalidRequest);
    }
}