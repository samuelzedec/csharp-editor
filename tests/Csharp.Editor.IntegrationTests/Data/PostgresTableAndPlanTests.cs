using Csharp.Editor.Core.Data;
using Csharp.Editor.IntegrationTests.Fixtures;

namespace Csharp.Editor.IntegrationTests.Data;

[Collection(PostgresCollection.Name)]
public sealed class PostgresTableAndPlanTests(PostgresFixture postgres)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(DisplayName = "Deve filtrar, ordenar e paginar as linhas da tabela")]
    [Trait("Category", "Success")]
    public async Task TablePage_FilterAndSort_ShouldReturnPage()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);
        var query = new TableQuery(postgres.Schema, "customer", [new ColumnFilter("name", FilterOperator.StartsWith, ["cliente 11"], IgnoreCase: true)], [new ColumnSort("id", Descending: true)]);

        // Act
        var page = (await service.WithAsync(id, connection => connection.TablePageAsync(query, 0, 100, Token))).Value;
        var count = await service.WithAsync(id, connection => connection.TableCountAsync(query, Token));

        // Assert
        page.Page.Rows.Count.ShouldBe(100);
        page.Page.Rows.Select(row => row[0]).Take(3).ShouldBe(["1199", "1198", "1197"]);
        page.Page.HasMore.ShouldBeTrue();
        count.Value.ShouldBe(111);
    }

    [Fact(DisplayName = "Deve filtrar por data e por booleano com os valores convertidos")]
    [Trait("Category", "Success")]
    public async Task TableCount_DateAndBoolean_ShouldConvert()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);
        var query = new TableQuery(postgres.Schema, "customer", [new ColumnFilter("created", FilterOperator.LessOrEqual, ["11/01/2026"]), new ColumnFilter("active", FilterOperator.Equals, ["sim"])], []);

        // Act
        var count = await service.WithAsync(id, connection => connection.TableCountAsync(query, Token));

        // Assert
        count.Value.ShouldBe(5);
    }

    [Fact(DisplayName = "Deve recusar filtro em coluna que a tabela não tem")]
    [Trait("Category", "Failed")]
    public async Task TablePage_UnknownColumn_ShouldFail()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);
        var query = new TableQuery(postgres.Schema, "customer", [new ColumnFilter("senha", FilterOperator.IsNotNull, [])], []);

        // Act
        var page = await service.WithAsync(id, connection => connection.TablePageAsync(query, 0, 5, Token));

        // Assert
        page.Error!.Code.ShouldBe(DataCodes.InvalidRequest);
    }

    [Fact(DisplayName = "Deve dar o plano com índice quando o filtro é pela chave")]
    [Trait("Category", "Success")]
    public async Task Explain_ByPrimaryKey_ShouldUseIndex()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);

        // Act
        var plan = await service.WithAsync(id, connection => connection.ExplainAsync("select * from customer where id = 10", Token));

        // Assert
        plan.Value!.Root.Operation.ShouldContain("Index");
        plan.Value.Root.Target.ShouldBe("customer (customer_pkey)");
    }

    [Fact(DisplayName = "Deve dar o plano genérico de consulta com parâmetros sem executá-la")]
    [Trait("Category", "Success")]
    public async Task Explain_WithParameters_ShouldUseGenericPlan()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);

        // Act
        var plan = await service.WithAsync(id, connection => connection.ExplainAsync("delete from orders where customer_id = $1", Token));
        var orders = await postgres.ScalarAsync($"select count(*) from {postgres.Schema}.orders");

        // Assert
        plan.Value!.Root.Operation.ShouldBe("ModifyTable");
        plan.Value.Root.Children.ShouldHaveSingleItem().Detail.ShouldNotBeNull().ShouldContain("$1");
        orders.ShouldBe(30L);
    }

    [Fact(DisplayName = "Deve recusar o plano de mais de uma instrução")]
    [Trait("Category", "Failed")]
    public async Task Explain_TwoStatements_ShouldFail()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);

        // Act
        var plan = await service.WithAsync(id, connection => connection.ExplainAsync("select 1; delete from orders", Token));

        // Assert
        plan.Error!.Code.ShouldBe(DataCodes.InvalidRequest);
    }

    [Fact(DisplayName = "Deve pedir a senha de novo quando ela for recusada")]
    [Trait("Category", "Failed")]
    public async Task Open_WrongPassword_ShouldAskAgain()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        service.Unlock(profile.Id, new Faker().Internet.Password(), remember: false);

        // Act
        var opened = await service.OpenAsync(profile, Token);

        // Assert
        opened.Error!.Code.ShouldBe(DataCodes.NeedsPassword);
    }
}