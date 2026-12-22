using Csharp.Editor.Core.Data;
using Csharp.Editor.IntegrationTests.Fixtures;

namespace Csharp.Editor.IntegrationTests.Data;

/// <summary>O SQL das consultas Dapper da DataSolution, lido do código como a IDE lê, explicado no PostgreSQL real.</summary>
[Collection(PostgresCollection.Name)]
public sealed class PostgresCodeSqlTests(PostgresFixture postgres)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory(DisplayName = "Deve explicar no PostgreSQL o SQL das strings do Dapper, com os parâmetros convertidos")]
    [Trait("Category", "Success")]
    [InlineData("where id = @id", "Index Scan")]
    [InlineData("where name like @name", "Seq Scan")]
    [InlineData("having sum(o.total)", "Aggregate")]
    [InlineData("update customer set active", "ModifyTable")]
    [InlineData("from active_customer", "Seq Scan")]
    public async Task Explain_DapperQuery_ShouldPlan(string marker, string operation)
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        using var sample = SampleWorkspace.Copy("DataSolution");
        var code = await File.ReadAllTextAsync(sample.PathOf("src", "Shop.Data", "Customers", "CustomerQueries.cs"), Token);
        var found = CodeSql.At(code, code.IndexOf(marker, StringComparison.Ordinal));
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);

        // Act
        var sql = CodeSql.ForDatabase(found!.Text, DatabaseKind.PostgreSql);
        var plan = await service.WithAsync(id, connection => connection.ExplainAsync(sql, Token));

        // Assert
        CodeSql.IsSql(found.Text).ShouldBeTrue();
        sql.ShouldNotContain("@");
        plan.IsSuccess.ShouldBeTrue(plan.IsFailure ? plan.Error.Message : null);
        Operations(plan.Value!.Root).ShouldContain(name => name.Contains(operation, StringComparison.Ordinal));
    }

    [Fact(DisplayName = "Deve explicar o UPDATE do código sem alterar o dado")]
    [Trait("Category", "Success")]
    public async Task Explain_DapperUpdate_ShouldNotWrite()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        using var sample = SampleWorkspace.Copy("DataSolution");
        var code = await File.ReadAllTextAsync(sample.PathOf("src", "Shop.Data", "Customers", "CustomerQueries.cs"), Token);
        var found = CodeSql.At(code, code.IndexOf("update customer", StringComparison.Ordinal));
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);
        var before = await postgres.ScalarAsync($"select count(*) from {postgres.Schema}.customer where active");

        // Act
        await service.WithAsync(id, connection => connection.ExplainAsync(CodeSql.ForDatabase(found!.Text, DatabaseKind.PostgreSql), Token));
        var after = await postgres.ScalarAsync($"select count(*) from {postgres.Schema}.customer where active");

        // Assert
        after.ShouldBe(before);
    }

    private static IEnumerable<string> Operations(PlanNode node) => node.Children.SelectMany(Operations).Prepend(node.Operation);
}