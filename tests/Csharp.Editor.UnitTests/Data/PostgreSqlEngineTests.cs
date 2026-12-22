using Csharp.Editor.Core.Data;
using Csharp.Editor.Data.Engines.PostgreSql;
using Csharp.Editor.UnitTests.Fakers.Core;

using Npgsql;

namespace Csharp.Editor.UnitTests.Data;

public sealed class PostgreSqlEngineTests
{
    private const string PostgresPlan = """
        [{"Plan": {"Node Type": "Hash Join", "Join Type": "Inner", "Total Cost": 120.5, "Plan Rows": 40, "Hash Cond": "(o.customer_id = c.id)",
          "Plans": [
            {"Node Type": "Seq Scan", "Relation Name": "orders", "Alias": "o", "Total Cost": 80, "Plan Rows": 25000, "Filter": "(upper((status)::text) = 'X'::text)"},
            {"Node Type": "Index Scan", "Relation Name": "customer", "Alias": "c", "Index Name": "customer_pkey", "Total Cost": 8.3, "Plan Rows": 1, "Index Cond": "(id = 1)"}
          ]}}]
        """;

    [Fact(DisplayName = "Deve montar a connection string do PostgreSQL sem pool e com as opções extras")]
    [Trait("Category", "Success")]
    public void CreateConnection_PostgresProfile_ShouldApplyFields()
    {
        // Arrange
        var profile = ConnectionProfileFaker.Of(DatabaseKind.PostgreSql).Generate() with { Options = "SSL Mode=Require" };
        var password = new Faker().Internet.Password();

        // Act
        using var connection = new PostgreSqlEngine().CreateConnection(profile, password);

        // Assert
        var builder = new NpgsqlConnectionStringBuilder(connection.ConnectionString);
        builder.Host.ShouldBe(profile.Host);
        builder.Database.ShouldBe(profile.Database);
        builder.Username.ShouldBe(profile.Username);
        builder.Pooling.ShouldBeFalse();
        builder.SslMode.ShouldBe(SslMode.Require);
    }

    [Fact(DisplayName = "Deve montar a árvore do plano JSON do PostgreSQL")]
    [Trait("Category", "Success")]
    public void ParsePlan_PostgresJson_ShouldBuildTree()
    {
        // Act
        var root = PostgreSqlEngine.ParsePlan(PostgresPlan);

        // Assert
        root.Operation.ShouldBe("Hash Join");
        root.Detail.ShouldBe("Hash Cond: (o.customer_id = c.id)");
        root.Children.Select(child => child.Target).ShouldBe(["orders o", "customer c (customer_pkey)"]);
        root.Children.Select(child => child.Id).ShouldBe([1, 2]);
        root.Children[0].Rows.ShouldBe(25000);
    }

    [Theory(DisplayName = "Deve contar os parâmetros posicionais fora de strings")]
    [Trait("Category", "Success")]
    [InlineData("select 1", 0)]
    [InlineData("select * from t where a = $1 and b = $3", 3)]
    [InlineData("select '$9' from t where a = $2", 2)]
    public void ParameterCount_Sql_ShouldReturnHighest(string sql, int expected)
    {
        // Act
        var count = PostgreSqlEngine.ParameterCount(sql);

        // Assert
        count.ShouldBe(expected);
    }
}