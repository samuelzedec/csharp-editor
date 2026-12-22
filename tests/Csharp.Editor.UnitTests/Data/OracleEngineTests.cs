using Csharp.Editor.Core.Data;
using Csharp.Editor.Data.Engines.Oracle;
using Csharp.Editor.UnitTests.Fakers.Core;

namespace Csharp.Editor.UnitTests.Data;

public sealed class OracleEngineTests
{
    [Fact(DisplayName = "Deve montar o EZConnect do Oracle com host, porta e serviço")]
    [Trait("Category", "Success")]
    public void DataSource_OracleProfile_ShouldUseEasyConnect()
    {
        // Arrange
        var profile = ConnectionProfileFaker.Of(DatabaseKind.Oracle).Generate() with { Host = "db.local", Port = 1521, Database = "ORCLPDB" };

        // Act
        var dataSource = OracleEngine.DataSource(profile);

        // Assert
        dataSource.ShouldBe("db.local:1521/ORCLPDB");
    }

    [Fact(DisplayName = "Deve usar o descritor do Oracle como está")]
    [Trait("Category", "Success")]
    public void DataSource_OracleDescriptor_ShouldKeepHost()
    {
        // Arrange
        const string descriptor = "(DESCRIPTION=(ADDRESS=(PROTOCOL=TCP)(HOST=db)(PORT=1521))(CONNECT_DATA=(SERVICE_NAME=X)))";
        var profile = ConnectionProfileFaker.Of(DatabaseKind.Oracle).Generate() with { Host = descriptor };

        // Act
        var dataSource = OracleEngine.DataSource(profile);

        // Assert
        dataSource.ShouldBe(descriptor);
    }

    [Theory(DisplayName = "Deve saber quais instruções confirmam a transação sozinhas no Oracle")]
    [Trait("Category", "Success")]
    [InlineData("create table t (a number)", true)]
    [InlineData("truncate table t", true)]
    [InlineData("update t set a = 1", false)]
    [InlineData("select 1 from dual", false)]
    public void CommitsImplicitly_OracleStatement_ShouldDetectDdl(string sql, bool expected)
    {
        // Act
        var commits = new OracleEngine().CommitsImplicitly(sql);

        // Assert
        commits.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve montar a árvore do Oracle pelas linhas da PLAN_TABLE")]
    [Trait("Category", "Success")]
    public void BuildPlan_OracleLines_ShouldNestByParent()
    {
        // Arrange
        OraclePlanLine[] lines =
        [
            new(0, null, "SELECT STATEMENT", null, null, null, 4, 1, null, null),
            new(1, 0, "TABLE ACCESS", "BY INDEX ROWID", "APP", "CUSTOMER", 4, 1, null, null),
            new(2, 1, "INDEX", "UNIQUE SCAN", "APP", "CUSTOMER_PK", 1, 1, "\"ID\"=:ID", null),
        ];

        // Act
        var root = OracleEngine.BuildPlan(lines);

        // Assert
        root.ShouldNotBeNull();
        var index = root.Children.ShouldHaveSingleItem().Children.ShouldHaveSingleItem();
        index.Operation.ShouldBe("INDEX UNIQUE SCAN");
        index.Target.ShouldBe("APP.CUSTOMER_PK");
        index.Detail.ShouldBe("access: \"ID\"=:ID");
    }

    [Fact(DisplayName = "Deve não ter plano quando a PLAN_TABLE vier vazia")]
    [Trait("Category", "Failed")]
    public void BuildPlan_NoLines_ShouldBeNull()
    {
        // Act
        var root = OracleEngine.BuildPlan([]);

        // Assert
        root.ShouldBeNull();
    }
}