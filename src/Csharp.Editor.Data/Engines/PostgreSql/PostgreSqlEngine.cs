using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;

using Npgsql;

namespace Csharp.Editor.Data.Engines.PostgreSql;

/// <summary>PostgreSQL pelo Npgsql. Comportamentos conferidos no spike (docs/reports/banco-spike.md).</summary>
internal sealed partial class PostgreSqlEngine : IDatabaseEngine
{
    public DatabaseKind Kind => DatabaseKind.PostgreSql;

    public EngineCapabilities Capabilities { get; } = new(
        DatabaseKind.PostgreSql,
        [ObjectKind.Table, ObjectKind.View, ObjectKind.MaterializedView, ObjectKind.Sequence, ObjectKind.Function, ObjectKind.Procedure, ObjectKind.Trigger, ObjectKind.Type],
        HasServerOutput: true,
        HasDependencies: false);

    public SqlDialect Dialect { get; } = new PostgreSqlDialect();

    public ICatalogReader Catalog { get; } = new PostgreSqlCatalog();

    public bool NeedsStatementSavepoint => true;

    public DbConnection CreateConnection(ConnectionProfile profile, string? password)
    {
        var builder = new NpgsqlConnectionStringBuilder(profile.Options ?? string.Empty)
        {
            Host = profile.Host,
            Port = profile.Port > 0 ? profile.Port : ConnectionProfile.DefaultPort(DatabaseKind.PostgreSql),
            Database = profile.Database,
            Username = profile.Username,
            ApplicationName = "Csharp.Editor",
            Timeout = 15,
            CommandTimeout = 0,
            Pooling = false,
        };
        if (password is not null)
            builder.Password = password;

        return new NpgsqlConnection(builder.ConnectionString);
    }

    public async Task PrepareAsync(DbConnection connection, ConnectionProfile profile, List<string>? messages, CancellationToken cancellationToken)
    {
        if (messages is not null && connection is NpgsqlConnection npgsql)
        {
            npgsql.Notice += (_, args) =>
            {
                lock (messages)
                    messages.Add($"{args.Notice.Severity}: {args.Notice.MessageText}");
            };
        }

        if (profile.DefaultSchema is { Length: > 0 } schema)
            await Db.ExecuteAsync(connection, $"SET search_path TO {Dialect.Quote(schema)}, public", cancellationToken).ConfigureAwait(false);
    }

    public async Task<ServerInfo> ServerInfoAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        var banner = await Db.ScalarAsync(connection, "SELECT version()", [], cancellationToken).ConfigureAwait(false);
        return new ServerInfo(connection.ServerVersion, banner as string ?? $"PostgreSQL {connection.ServerVersion}");
    }

    public async Task<string> CurrentSchemaAsync(DbConnection connection, CancellationToken cancellationToken) =>
        await Db.ScalarAsync(connection, "SELECT current_schema()", [], cancellationToken).ConfigureAwait(false) as string ?? "public";

    public Task ReadMessagesAsync(DbConnection connection, List<string> messages, CancellationToken cancellationToken) => Task.CompletedTask;

    public void Configure(DbCommand command) => command.CommandTimeout = 0;

    public CellValue Read(DbDataReader reader, int ordinal, ResultColumn column, int maxChars)
    {
        if (reader.IsDBNull(ordinal))
            return default;

        try
        {
            return column.DataType == "date"
                ? Cells.Format(reader.GetFieldValue<DateOnly>(ordinal), maxChars)
                : Cells.Format(reader.GetValue(ordinal), maxChars);
        }
        catch (Exception exception) when (exception is InvalidCastException or NotSupportedException or OverflowException)
        {
            return new($"(tipo {column.DataType} não suportado)", false, null, null);
        }
    }

    public Error Translate(DbException exception, string code)
    {
        if (exception is not PostgresException postgres)
            return Error.Failure(exception.Message, code);

        var message = $"{postgres.SqlState}: {postgres.MessageText}";
        if (postgres.Detail is { Length: > 0 } detail)
            message += $"\n{detail}";
        if (postgres.Hint is { Length: > 0 } hint)
            message += $"\nDica: {hint}";

        return postgres.SqlState == PostgresErrorCodes.ReadOnlySqlTransaction
            ? Error.Conflict(message, DataCodes.WriteRefused)
            : Error.Failure(message, code);
    }

    public bool IsAuthenticationFailure(DbException exception) =>
        exception is PostgresException { SqlState: PostgresErrorCodes.InvalidPassword or PostgresErrorCodes.InvalidAuthorizationSpecification };

    public bool CommitsImplicitly(string statement) => false;

    /// <summary>
    /// <c>EXPLAIN (FORMAT JSON)</c> numa transação somente leitura, desfeita no fim. Com parâmetros <c>$1</c>, prepara
    /// a instrução e força o plano genérico: o <c>GENERIC_PLAN</c> não passa pelo Npgsql (spike).
    /// </summary>
    public async Task<Result<ExecutionPlan>> ExplainAsync(DbConnection connection, string sql, CancellationToken cancellationToken)
    {
        var statement = sql.Trim().TrimEnd(';').Trim();
        if (!SqlScript.IsSingleStatement(statement, DatabaseKind.PostgreSql))
            return Error.Validation("O plano é de uma instrução por vez.", DataCodes.InvalidRequest);

        if (SqlScript.Words(statement, DatabaseKind.PostgreSql).FirstOrDefault() is { } first && first.Equals("EXPLAIN", StringComparison.OrdinalIgnoreCase))
            return Error.Validation("Passe a instrução sem EXPLAIN.", DataCodes.InvalidRequest);

        var parameters = ParameterCount(statement);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Db.ExecuteAsync(connection, Dialect.ReadOnlyTransaction, cancellationToken, transaction).ConfigureAwait(false);
            string json;
            if (parameters == 0)
            {
                json = (string)(await Db.ScalarAsync(connection, "EXPLAIN (FORMAT JSON) " + statement, [], cancellationToken, transaction).ConfigureAwait(false))!;
            }
            else
            {
                await Db.ExecuteAsync(connection, "SET LOCAL plan_cache_mode = force_generic_plan", cancellationToken, transaction).ConfigureAwait(false);
                await Db.ExecuteAsync(connection, "PREPARE csharp_editor_plan AS " + statement, cancellationToken, transaction).ConfigureAwait(false);
                var nulls = string.Join(", ", Enumerable.Repeat("NULL", parameters));
                json = (string)(await Db.ScalarAsync(connection, $"EXPLAIN (FORMAT JSON) EXECUTE csharp_editor_plan({nulls})", [], cancellationToken, transaction).ConfigureAwait(false))!;
                await Db.ExecuteAsync(connection, "DEALLOCATE csharp_editor_plan", cancellationToken, transaction).ConfigureAwait(false);
            }

            var root = ParsePlan(json);
            return new ExecutionPlan(root, PlanAdvisor.Review(root));
        }
        catch (DbException exception)
        {
            return Translate(exception, DataCodes.QueryFailed);
        }
        finally
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Maior <c>$n</c> fora de strings e comentários.</summary>
    internal static int ParameterCount(string sql)
    {
        var max = 0;
        foreach (Match match in PositionalParameter().Matches(SqlScript.StripLiterals(sql, DatabaseKind.PostgreSql)))
            max = Math.Max(max, int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture));

        return max;
    }

    internal static PlanNode ParsePlan(string json)
    {
        using var document = JsonDocument.Parse(json);
        var plan = document.RootElement[0].GetProperty("Plan");
        var next = 0;
        return Node(plan, ref next);
    }

    private static PlanNode Node(JsonElement element, ref int next)
    {
        var id = next++;
        var operation = element.GetProperty("Node Type").GetString()!;
        if (Text(element, "Join Type") is { } join && join != "Inner")
            operation += $" ({join})";
        if (Text(element, "Strategy") is { } strategy && operation == "Aggregate")
            operation += $" ({strategy})";

        var relation = Text(element, "Relation Name");
        if (Text(element, "Alias") is { } alias && relation is not null && alias != relation)
            relation += $" {alias}";
        var index = Text(element, "Index Name");
        var target = (relation, index) switch
        {
            ({ } table, { } name) => $"{table} ({name})",
            ({ } table, null) => table,
            (null, { } name) => name,
            _ => Text(element, "Function Name") ?? Text(element, "CTE Name"),
        };

        List<string> details = [];
        foreach (var key in (string[])["Index Cond", "Recheck Cond", "Hash Cond", "Merge Cond", "Join Filter", "Filter", "Sort Key", "Group Key"])
        {
            if (!element.TryGetProperty(key, out var value))
                continue;

            var text = value.ValueKind == JsonValueKind.Array
                ? string.Join(", ", value.EnumerateArray().Select(item => item.GetString()))
                : value.GetString();
            details.Add($"{key}: {text}");
        }

        List<PlanNode> children = [];
        if (element.TryGetProperty("Plans", out var plans))
        {
            foreach (var child in plans.EnumerateArray())
                children.Add(Node(child, ref next));
        }

        return new PlanNode(
            id,
            operation,
            target,
            Number(element, "Total Cost"),
            Number(element, "Plan Rows"),
            details.Count == 0 ? null : string.Join("\n", details),
            children);
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static double? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;

    [GeneratedRegex(@"\$(\d+)")]
    private static partial Regex PositionalParameter();
}

internal sealed class PostgreSqlDialect : SqlDialect
{
    private static readonly HashSet<string> Numbers = new(StringComparer.OrdinalIgnoreCase)
    {
        "smallint", "integer", "bigint", "numeric", "decimal", "real", "double precision", "money", "oid",
        "int2", "int4", "int8", "float4", "float8", "serial", "bigserial", "smallserial",
    };

    private static readonly HashSet<string> Texts = new(StringComparer.OrdinalIgnoreCase)
    {
        "text", "character varying", "varchar", "character", "char", "bpchar", "name", "uuid", "citext", "inet", "cidr", "macaddr",
    };

    public override char ParameterPrefix => '@';

    public override ColumnType TypeOf(string dataType)
    {
        var type = dataType.Trim();
        if (type.EndsWith("[]", StringComparison.Ordinal))
            return ColumnType.Other;

        var parenthesis = type.IndexOf('(', StringComparison.Ordinal);
        var bare = parenthesis < 0 ? type : type[..parenthesis].Trim();
        if (Numbers.Contains(bare))
            return ColumnType.Number;
        if (Texts.Contains(bare))
            return ColumnType.Text;
        if (bare.StartsWith("timestamp", StringComparison.OrdinalIgnoreCase) || bare.StartsWith("time", StringComparison.OrdinalIgnoreCase) || bare.Equals("date", StringComparison.OrdinalIgnoreCase))
            return ColumnType.Date;
        if (bare is "boolean" or "bool")
            return ColumnType.Boolean;
        if (bare == "bytea")
            return ColumnType.Binary;
        if (bare is "json" or "jsonb" or "xml")
            return ColumnType.Large;

        return ColumnType.Other;
    }

    protected override string TextOf(string quotedColumn, ColumnType type) =>
        type is ColumnType.Text or ColumnType.Large ? quotedColumn : $"CAST({quotedColumn} AS text)";
}