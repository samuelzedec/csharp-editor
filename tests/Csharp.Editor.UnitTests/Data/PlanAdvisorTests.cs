using Csharp.Editor.Core.Data;
using Csharp.Editor.Data.Engines;
using Csharp.Editor.Data.Engines.PostgreSql;

namespace Csharp.Editor.UnitTests.Data;

public sealed class PlanAdvisorTests
{
    private const string PostgresPlan = """
        [{"Plan": {"Node Type": "Hash Join", "Join Type": "Inner", "Total Cost": 120.5, "Plan Rows": 40, "Hash Cond": "(o.customer_id = c.id)",
          "Plans": [
            {"Node Type": "Seq Scan", "Relation Name": "orders", "Alias": "o", "Total Cost": 80, "Plan Rows": 25000, "Filter": "(upper((status)::text) = 'X'::text)"},
            {"Node Type": "Index Scan", "Relation Name": "customer", "Alias": "c", "Index Name": "customer_pkey", "Total Cost": 8.3, "Plan Rows": 1, "Index Cond": "(id = 1)"}
          ]}}]
        """;

    [Fact(DisplayName = "Deve apontar leitura completa grande e função sobre coluna")]
    [Trait("Category", "Success")]
    public void Review_LargeSeqScanWithFunction_ShouldWarnTwice()
    {
        // Arrange
        var root = PostgreSqlEngine.ParsePlan(PostgresPlan);

        // Act
        var warnings = PlanAdvisor.Review(root);

        // Assert
        warnings.Select(warning => warning.NodeId).ShouldBe([1, 1]);
        warnings[0].Message.ShouldContain("Leitura completa de orders o");
        warnings[1].Message.ShouldContain("Função sobre a coluna");
    }

    [Fact(DisplayName = "Deve ficar quieto quando a leitura completa é de tabela pequena")]
    [Trait("Category", "Success")]
    public void Review_SmallFullScan_ShouldNotWarn()
    {
        // Arrange
        var root = new PlanNode(0, "TABLE ACCESS FULL", "APP.CONFIG", 3, 12, null, []);

        // Act
        var warnings = PlanAdvisor.Review(root);

        // Assert
        warnings.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve apontar produto cartesiano no Oracle")]
    [Trait("Category", "Success")]
    public void Review_OracleCartesian_ShouldWarn()
    {
        // Arrange
        var root = new PlanNode(1, "MERGE JOIN CARTESIAN", null, 900, 1000, null, []);

        // Act
        var warnings = PlanAdvisor.Review(root);

        // Assert
        warnings.ShouldHaveSingleItem().Message.ShouldContain("Produto cartesiano");
    }
}