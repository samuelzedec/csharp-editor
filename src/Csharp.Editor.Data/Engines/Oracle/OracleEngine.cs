using System.Data;
using System.Data.Common;
using System.Globalization;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;

using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;

namespace Csharp.Editor.Data.Engines.Oracle;

/// <summary>Oracle pelo driver gerenciado, sem Instant Client (ADR-0019).</summary>
internal sealed class OracleEngine : IDatabaseEngine
{
    private const string StatementId = "CSHARP_EDITOR";

    private static readonly HashSet<string> ImplicitCommit = new(StringComparer.OrdinalIgnoreCase)
    {
        "CREATE", "ALTER", "DROP", "TRUNCATE", "GRANT", "REVOKE", "RENAME", "COMMENT", "ANALYZE", "AUDIT", "NOAUDIT", "PURGE", "FLASHBACK",
    };

    public DatabaseKind Kind => DatabaseKind.Oracle;

    public EngineCapabilities Capabilities { get; } = new(DatabaseKind.Oracle, Enum.GetValues<ObjectKind>(), HasServerOutput: true, HasDependencies: true);

    public SqlDialect Dialect { get; } = new OracleDialect();

    public ICatalogReader Catalog { get; } = new OracleCatalog();

    public bool NeedsStatementSavepoint => false;

    /// <summary>
    /// <c>host:porta/serviço</c> (EZConnect). Sem porta, o host vale como está: um alias do <c>tnsnames.ora</c> ou
    /// um descritor <c>(DESCRIPTION=...)</c>.
    /// </summary>
    public DbConnection CreateConnection(ConnectionProfile profile, string? password)
    {
        var builder = new OracleConnectionStringBuilder(profile.Options ?? string.Empty)
        {
            UserID = profile.Username,
            DataSource = DataSource(profile),
            ConnectionTimeout = 15,
            Pooling = false,
        };
        if (password is not null)
            builder.Password = password;

        return new OracleConnection(builder.ConnectionString);
    }

    internal static string DataSource(ConnectionProfile profile) =>
        profile.Host.TrimStart().StartsWith('(') || profile.Port <= 0
            ? profile.Host
            : $"{profile.Host}:{profile.Port}/{profile.Database}";

    public async Task PrepareAsync(DbConnection connection, ConnectionProfile profile, List<string>? messages, CancellationToken cancellationToken)
    {
        if (profile.DefaultSchema is { Length: > 0 } schema)
            await Db.ExecuteAsync(connection, $"ALTER SESSION SET CURRENT_SCHEMA = {Dialect.Quote(schema)}", cancellationToken).ConfigureAwait(false);

        if (messages is not null)
            await Db.ExecuteAsync(connection, "BEGIN DBMS_OUTPUT.ENABLE(NULL); END;", cancellationToken).ConfigureAwait(false);
    }

    public async Task<ServerInfo> ServerInfoAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            var banner = await Db.ScalarAsync(connection, "SELECT banner FROM v$version WHERE ROWNUM = 1", [], cancellationToken).ConfigureAwait(false);
            return new ServerInfo(connection.ServerVersion, banner as string ?? $"Oracle {connection.ServerVersion}");
        }
        catch (OracleException)
        {
            return new ServerInfo(connection.ServerVersion, $"Oracle {connection.ServerVersion}");
        }
    }

    public async Task<string> CurrentSchemaAsync(DbConnection connection, CancellationToken cancellationToken) =>
        (string)(await Db.ScalarAsync(connection, "SELECT SYS_CONTEXT('USERENV', 'CURRENT_SCHEMA') FROM dual", [], cancellationToken).ConfigureAwait(false))!;

    /// <summary>Lê o <c>DBMS_OUTPUT</c> linha a linha, até 10 mil linhas por instrução.</summary>
    public async Task ReadMessagesAsync(DbConnection connection, List<string> messages, CancellationToken cancellationToken)
    {
        await using var command = Db.Command(connection, "BEGIN DBMS_OUTPUT.GET_LINE(:line, :status); END;");
        var line = command.CreateParameter();
        line.ParameterName = "line";
        line.DbType = DbType.String;
        line.Size = 32767;
        line.Direction = ParameterDirection.Output;
        var status = command.CreateParameter();
        status.ParameterName = "status";
        status.DbType = DbType.Int32;
        status.Direction = ParameterDirection.Output;
        command.Parameters.Add(line);
        command.Parameters.Add(status);

        for (var count = 0; count < 10_000; count++)
        {
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            if (Convert.ToInt32(status.Value is OracleDecimal number ? number.Value : status.Value, CultureInfo.InvariantCulture) != 0)
                break;

            messages.Add(line.Value is DBNull or null ? string.Empty : line.Value.ToString() ?? string.Empty);
        }
    }

    public void Configure(DbCommand command)
    {
        command.CommandTimeout = 0;
        if (command is OracleCommand oracle)
            oracle.InitialLOBFetchSize = 32_768;
    }

    public CellValue Read(DbDataReader reader, int ordinal, ResultColumn column, int maxChars)
    {
        if (reader.IsDBNull(ordinal))
            return default;

        var type = column.DataType.ToUpperInvariant();
        try
        {
            if (reader is OracleDataReader oracle)
            {
                switch (type)
                {
                    case "DECIMAL" or "NUMBER":
                        return new(oracle.GetOracleDecimal(ordinal).ToString(), false, null, null);
                    case "CLOB" or "NCLOB" or "LONG":
                        return Cells.ReadChars(reader, ordinal, maxChars);
                    case "BLOB" or "LONGRAW" or "LONG RAW":
                        return Cells.ReadBytes(reader, ordinal, maxChars);
                    case "BFILE":
                        return new("(BFILE)", false, null, null);
                    case "XMLTYPE":
                        return Cells.Cut(oracle.GetOracleXmlType(ordinal).Value, maxChars);
                    case "TIMESTAMPTZ" or "TIMESTAMPLTZ" or "INTERVALYM" or "INTERVALDS":
                        return Cells.Cut(oracle.GetProviderSpecificValue(ordinal)?.ToString() ?? string.Empty, maxChars);
                }
            }

            return Cells.Format(reader.GetValue(ordinal), maxChars);
        }
        catch (Exception exception) when (exception is InvalidCastException or NotSupportedException or OverflowException or OracleException)
        {
            return new($"(tipo {column.DataType} não suportado)", false, null, null);
        }
    }

    public Error Translate(DbException exception, string code) => exception switch
    {
        OracleException { Number: 1031 or 16000 } => Error.Conflict(exception.Message, DataCodes.WriteRefused),
        _ => Error.Failure(exception.Message, code),
    };

    public bool IsAuthenticationFailure(DbException exception) => exception is OracleException { Number: 1017 or 1005 or 28000 or 28001 };

    public bool CommitsImplicitly(string statement) =>
        SqlScript.Words(statement, DatabaseKind.Oracle).FirstOrDefault() is { } first && ImplicitCommit.Contains(first);

    /// <summary><c>EXPLAIN PLAN</c> grava na <c>PLAN_TABLE</c>: lê as linhas e desfaz a transação, como o OraView.</summary>
    public async Task<Result<ExecutionPlan>> ExplainAsync(DbConnection connection, string sql, CancellationToken cancellationToken)
    {
        var statement = sql.Trim().TrimEnd(';').Trim();
        if (statement.EndsWith('/'))
            statement = statement[..^1].TrimEnd();

        if (!SqlScript.IsSingleStatement(statement, DatabaseKind.Oracle))
            return Error.Validation("O plano é de uma instrução por vez.", DataCodes.InvalidRequest);

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Db.ExecuteAsync(connection, $"EXPLAIN PLAN SET STATEMENT_ID = '{StatementId}' FOR {statement}", cancellationToken, transaction).ConfigureAwait(false);
            var lines = await Db.QueryAsync(
                connection,
                """
                SELECT id, parent_id, operation, options, object_owner, object_name, cost, cardinality,
                       access_predicates, filter_predicates
                  FROM plan_table
                 WHERE statement_id = :id
                 ORDER BY id
                """,
                [new("id", StatementId)],
                reader => new OraclePlanLine(
                    (int)reader.Long(0)!.Value,
                    (int?)reader.Long(1),
                    reader.GetString(2),
                    reader.Text(3),
                    reader.Text(4),
                    reader.Text(5),
                    reader.Long(6),
                    reader.Long(7),
                    reader.Text(8),
                    reader.Text(9)),
                cancellationToken,
                transaction).ConfigureAwait(false);

            if (BuildPlan(lines) is not { } root)
                return Error.Failure("O Oracle não devolveu plano para a instrução.", DataCodes.QueryFailed);

            return new ExecutionPlan(root, PlanAdvisor.Review(root));
        }
        catch (OracleException exception)
        {
            return Translate(exception, DataCodes.QueryFailed);
        }
        finally
        {
            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    internal static PlanNode? BuildPlan(IReadOnlyList<OraclePlanLine> lines)
    {
        var children = lines.Where(line => line.ParentId is not null).ToLookup(line => line.ParentId!.Value);
        return lines.FirstOrDefault(line => line.ParentId is null) is { } root ? Node(root) : null;

        PlanNode Node(OraclePlanLine line)
        {
            List<string> details = [];
            if (line.Access is { Length: > 0 } access)
                details.Add($"access: {access}");
            if (line.Filter is { Length: > 0 } filter)
                details.Add($"filter: {filter}");

            var target = line.ObjectName is null ? null : line.ObjectOwner is null ? line.ObjectName : $"{line.ObjectOwner}.{line.ObjectName}";
            return new PlanNode(
                line.Id,
                line.Options is { Length: > 0 } options ? $"{line.Operation} {options}" : line.Operation,
                target,
                line.Cost,
                line.Cardinality,
                details.Count == 0 ? null : string.Join("\n", details),
                [.. children[line.Id].Select(Node)]);
        }
    }
}

internal sealed record OraclePlanLine(int Id, int? ParentId, string Operation, string? Options, string? ObjectOwner, string? ObjectName, long? Cost, long? Cardinality, string? Access, string? Filter);

internal sealed class OracleDialect : SqlDialect
{
    public override char ParameterPrefix => ':';

    public override ColumnType TypeOf(string dataType) => OracleTypes.KindOf(dataType);

    protected override string TextOf(string quotedColumn, ColumnType type) =>
        type is ColumnType.Text or ColumnType.Large ? quotedColumn : $"TO_CHAR({quotedColumn})";
}

/// <summary>Tipos do Oracle, portados do OraView (<c>crates/oracle/src/catalog/declared_type.rs</c>).</summary>
internal static class OracleTypes
{
    /// <summary>Família de um tipo do dicionário (<c>TIMESTAMP(6) WITH TIME ZONE</c>) ou do driver (<c>TimeStampTZ</c>).</summary>
    public static ColumnType KindOf(string dataType)
    {
        var upper = dataType.ToUpperInvariant();
        var parenthesis = upper.IndexOf('(', StringComparison.Ordinal);
        var bare = (parenthesis < 0 ? upper : upper[..parenthesis]).Trim();
        return bare switch
        {
            "NUMBER" or "FLOAT" or "BINARY_FLOAT" or "BINARY_DOUBLE" or "INTEGER" or "DECIMAL" or "DOUBLE" or "SINGLE"
                or "INT16" or "INT32" or "INT64" or "BINARYFLOAT" or "BINARYDOUBLE" or "BYTE" => ColumnType.Number,
            "DATE" => ColumnType.Date,
            _ when bare.StartsWith("TIMESTAMP", StringComparison.Ordinal) => ColumnType.Date,
            "CHAR" or "VARCHAR2" or "NCHAR" or "NVARCHAR2" or "LONG" or "ROWID" or "UROWID" or "VARCHAR" => ColumnType.Text,
            "CLOB" or "NCLOB" or "BLOB" or "BFILE" or "XMLTYPE" => ColumnType.Large,
            "RAW" or "LONG RAW" or "LONGRAW" => ColumnType.Binary,
            "BOOLEAN" => ColumnType.Boolean,
            _ => ColumnType.Other,
        };
    }

    /// <summary>O tipo como se escreve no DDL: <c>NUMBER(10,2)</c>, <c>VARCHAR2(40 CHAR)</c>.</summary>
    public static string Declared(string dataType, int dataLength, int? precision, int? scale, string? charUsed, int charLength) => dataType switch
    {
        "NUMBER" => (precision, scale) switch
        {
            ({ } p, 0 or null) => $"NUMBER({p})",
            ({ } p, { } s) => $"NUMBER({p},{s})",
            (null, 0) => "NUMBER(*,0)",
            _ => "NUMBER",
        },
        "FLOAT" => precision is { } p ? $"FLOAT({p})" : "FLOAT",
        "VARCHAR2" or "CHAR" when charUsed == "C" => $"{dataType}({charLength} CHAR)",
        "VARCHAR2" or "CHAR" or "RAW" => $"{dataType}({dataLength})",
        "NVARCHAR2" or "NCHAR" => $"{dataType}({charLength})",
        _ => dataType,
    };
}