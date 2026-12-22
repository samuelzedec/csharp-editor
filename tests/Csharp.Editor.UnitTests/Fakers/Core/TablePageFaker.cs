using Csharp.Editor.Core.Data;
using Csharp.Editor.Protocol.Data;

namespace Csharp.Editor.UnitTests.Fakers.Core;

/// <summary>Página de uma tabela de clientes (id, nome, cidade_id) com <paramref name="rows"/> linhas.</summary>
internal static class TablePageFaker
{
    public static readonly IReadOnlyList<ResultColumn> Columns =
    [
        new("id", "integer", ColumnType.Number),
        new("nome", "text", ColumnType.Text),
        new("cidade_id", "integer", ColumnType.Number),
    ];

    public static TablePage Customers(int rows, bool hasMore = false, IReadOnlyList<CellTruncation>? truncated = null)
    {
        var faker = new Faker();
        var values = Enumerable.Range(1, rows)
            .Select(index => new string?[] { index.ToString(System.Globalization.CultureInfo.InvariantCulture), faker.Name.FullName(), faker.Random.Int(1, 99).ToString(System.Globalization.CultureInfo.InvariantCulture) })
            .ToList();
        return new TablePage(Columns, new ResultPage(values, truncated ?? [], hasMore, HitSizeLimit: false) { ValuesId = truncated is { Count: > 0 } ? faker.Random.Guid().ToString("n") : null });
    }
}