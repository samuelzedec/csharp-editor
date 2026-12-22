using System.Globalization;
using System.Text;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;

namespace Csharp.Editor.Data.Engines;

/// <summary>Parâmetro de uma consulta montada pelo servidor; o nome não tem prefixo.</summary>
internal sealed record SqlParameter(string Name, object Value);

/// <summary>SQL montado pelo servidor, com cada valor da pessoa em bind.</summary>
internal sealed record BuiltQuery(string Sql, IReadOnlyList<SqlParameter> Parameters);

/// <summary>O que muda na escrita de SQL entre os bancos: aspas, parâmetros, tipos e paginação.</summary>
internal abstract class SqlDialect
{
    private static readonly string[] DateFormats =
    [
        "dd/MM/yyyy", "dd/MM/yyyy HH:mm", "dd/MM/yyyy HH:mm:ss",
        "yyyy-MM-dd", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss",
    ];

    /// <summary>Prefixo de parâmetro no SQL: <c>:</c> no Oracle, <c>@</c> no PostgreSQL.</summary>
    public abstract char ParameterPrefix { get; }

    public abstract ColumnType TypeOf(string dataType);

    /// <summary>Instrução que deixa a transação atual somente leitura; roda logo depois de abri-la.</summary>
    public string ReadOnlyTransaction => "SET TRANSACTION READ ONLY";

    public string Quote(string identifier) => '"' + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + '"';

    public string QualifiedName(string schema, string name) => $"{Quote(schema)}.{Quote(name)}";

    /// <summary>Linhas de uma tabela com filtros, ordenação e página. Colunas desconhecidas viram erro de validação.</summary>
    public Result<BuiltQuery> TablePage(TableQuery query, IReadOnlyList<TableColumn> columns, int offset, int pageSize)
    {
        var where = Where(query, columns);
        if (where.IsFailure)
            return where.Error;

        var sql = new StringBuilder($"SELECT * FROM {QualifiedName(query.Schema, query.Table)}");
        sql.Append(where.Value.Sql);

        if (query.Sort.Count > 0)
        {
            List<string> order = [];
            foreach (var sort in query.Sort)
            {
                if (Find(columns, sort.Column) is not { } column)
                    return UnknownColumn(sort.Column);

                order.Add(Quote(column.Name) + (sort.Descending ? " DESC" : " ASC"));
            }

            sql.Append(" ORDER BY ").AppendJoin(", ", order);
        }

        sql.Append(CultureInfo.InvariantCulture, $" OFFSET {Math.Max(0, offset)} ROWS FETCH NEXT {Math.Max(1, pageSize) + 1} ROWS ONLY");
        return new BuiltQuery(sql.ToString(), where.Value.Parameters);
    }

    public Result<BuiltQuery> TableCount(TableQuery query, IReadOnlyList<TableColumn> columns)
    {
        var where = Where(query, columns);
        if (where.IsFailure)
            return where.Error;

        return new BuiltQuery($"SELECT COUNT(*) FROM {QualifiedName(query.Schema, query.Table)}{where.Value.Sql}", where.Value.Parameters);
    }

    private Result<BuiltQuery> Where(TableQuery query, IReadOnlyList<TableColumn> columns)
    {
        if (query.Filters.Count == 0)
            return new BuiltQuery(string.Empty, []);

        List<string> conditions = [];
        List<SqlParameter> parameters = [];
        foreach (var filter in query.Filters)
        {
            if (Find(columns, filter.Column) is not { } column)
                return UnknownColumn(filter.Column);

            var condition = Condition(filter, column, parameters);
            if (condition.IsFailure)
                return condition.Error;

            conditions.Add(condition.Value);
        }

        return new BuiltQuery(" WHERE " + string.Join(" AND ", conditions), parameters);
    }

    private Result<string> Condition(ColumnFilter filter, TableColumn column, List<SqlParameter> parameters)
    {
        var type = TypeOf(column.DataType);
        var name = Quote(column.Name);
        var textual = filter.Operator is FilterOperator.Contains or FilterOperator.StartsWith or FilterOperator.EndsWith or FilterOperator.Like;
        var target = textual ? TextOf(name, type) : name;
        if (filter.IgnoreCase && (textual || type == ColumnType.Text))
            target = $"UPPER({target})";

        string Bind(object value)
        {
            var parameterName = "p" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameters.Add(new SqlParameter(parameterName, value));
            var placeholder = ParameterPrefix + parameterName;
            return filter.IgnoreCase && value is string ? $"UPPER({placeholder})" : placeholder;
        }

        Result<object> Value(int index) =>
            index < filter.Values.Count
                ? textual ? filter.Values[index] : Convert(filter.Values[index], type, column.Name)
                : Error.Validation($"Falta valor no filtro de {column.Name}.", DataCodes.InvalidRequest);

        switch (filter.Operator)
        {
            case FilterOperator.IsNull:
                return $"{name} IS NULL";
            case FilterOperator.IsNotNull:
                return $"{name} IS NOT NULL";
            case FilterOperator.In:
                if (filter.Values.Count == 0)
                    return Error.Validation($"Informe ao menos um valor no filtro de {column.Name}.", DataCodes.InvalidRequest);

                List<string> items = [];
                for (var index = 0; index < filter.Values.Count; index++)
                {
                    var item = Value(index);
                    if (item.IsFailure)
                        return item.Error;
                    items.Add(Bind(item.Value));
                }

                return $"{target} IN ({string.Join(", ", items)})";
            case FilterOperator.Between:
                var low = Value(0);
                var high = Value(1);
                if (low.IsFailure)
                    return low.Error;
                if (high.IsFailure)
                    return high.Error;
                return $"{target} BETWEEN {Bind(low.Value)} AND {Bind(high.Value)}";
        }

        var single = Value(0);
        if (single.IsFailure)
            return single.Error;

        return filter.Operator switch
        {
            FilterOperator.Equals => $"{target} = {Bind(single.Value)}",
            FilterOperator.NotEquals => $"{target} <> {Bind(single.Value)}",
            FilterOperator.Less => $"{target} < {Bind(single.Value)}",
            FilterOperator.LessOrEqual => $"{target} <= {Bind(single.Value)}",
            FilterOperator.Greater => $"{target} > {Bind(single.Value)}",
            FilterOperator.GreaterOrEqual => $"{target} >= {Bind(single.Value)}",
            FilterOperator.Contains => $"{target} LIKE {Bind("%" + EscapeLike((string)single.Value) + "%")} ESCAPE '\\'",
            FilterOperator.StartsWith => $"{target} LIKE {Bind(EscapeLike((string)single.Value) + "%")} ESCAPE '\\'",
            FilterOperator.EndsWith => $"{target} LIKE {Bind("%" + EscapeLike((string)single.Value))} ESCAPE '\\'",
            FilterOperator.Like => $"{target} LIKE {Bind(single.Value)}",
            _ => Error.Validation($"Operador {filter.Operator} não suportado.", DataCodes.InvalidRequest),
        };
    }

    /// <summary>A coluna como texto, para filtros de texto em colunas de outros tipos.</summary>
    protected abstract string TextOf(string quotedColumn, ColumnType type);

    internal static Result<object> Convert(string value, ColumnType type, string column)
    {
        switch (type)
        {
            case ColumnType.Number:
                var normalized = value.Trim();
                if (normalized.Contains(',', StringComparison.Ordinal))
                    normalized = normalized.Replace(".", string.Empty, StringComparison.Ordinal).Replace(',', '.');

                return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out var number)
                    ? number
                    : Error.Validation($"'{value}' não é um número válido para {column}.", DataCodes.InvalidRequest);
            case ColumnType.Date:
                return DateTime.TryParseExact(value.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                    ? date
                    : Error.Validation($"'{value}' não é uma data válida para {column}. Use 16/10/2026 ou 2026-10-16 14:30.", DataCodes.InvalidRequest);
            case ColumnType.Boolean:
                return value.Trim().ToLowerInvariant() switch
                {
                    "true" or "1" or "sim" or "s" or "t" => true,
                    "false" or "0" or "não" or "nao" or "n" or "f" => false,
                    _ => Error.Validation($"'{value}' não é verdadeiro nem falso para {column}.", DataCodes.InvalidRequest),
                };
            default:
                return value;
        }
    }

    internal static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private static TableColumn? Find(IReadOnlyList<TableColumn> columns, string name) =>
        columns.FirstOrDefault(column => column.Name.Equals(name, StringComparison.Ordinal))
        ?? columns.FirstOrDefault(column => column.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static Error UnknownColumn(string name) => Error.Validation($"A coluna '{name}' não existe nesta tabela.", DataCodes.InvalidRequest);
}