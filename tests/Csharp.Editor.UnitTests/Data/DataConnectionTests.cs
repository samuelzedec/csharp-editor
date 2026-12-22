using Csharp.Editor.Data.Sessions;

namespace Csharp.Editor.UnitTests.Data;

public sealed class DataConnectionTests
{
    [Theory(DisplayName = "Deve reconhecer COMMIT e ROLLBACK simples")]
    [Trait("Category", "Success")]
    [InlineData("commit", true)]
    [InlineData("COMMIT WORK", true)]
    [InlineData("end", true)]
    [InlineData("rollback", false)]
    [InlineData("abort", false)]
    [InlineData("rollback to savepoint a", null)]
    public void EndsTransaction_Statement_ShouldMapToDriver(string sql, bool? expected)
    {
        // Act
        var ends = DataConnection.EndsTransaction(sql);

        // Assert
        ends.ShouldBe(expected);
    }
}