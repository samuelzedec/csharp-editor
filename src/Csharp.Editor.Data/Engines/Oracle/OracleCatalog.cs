using System.Data.Common;
using System.Globalization;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;

using Oracle.ManagedDataAccess.Client;

namespace Csharp.Editor.Data.Engines.Oracle;

/// <summary>Catálogo do Oracle pelas views <c>ALL_*</c>, com as consultas portadas do OraView (<c>crates/oracle/src/catalog</c>).</summary>
internal sealed class OracleCatalog : ICatalogReader
{
    private const string Schemas = "SELECT username FROM all_users ORDER BY username";

    private const string SchemaObjects = """
        SELECT object_name, object_type, status
          FROM all_objects
         WHERE owner = :owner
           AND object_type IN ('TABLE', 'VIEW', 'MATERIALIZED VIEW', 'SEQUENCE', 'PACKAGE',
                               'PROCEDURE', 'FUNCTION', 'TRIGGER', 'SYNONYM', 'TYPE')
           AND secondary = 'N'
           AND object_name NOT LIKE 'BIN$%'
         ORDER BY object_name
        """;

    private const string SynonymTarget = """
        SELECT table_owner, table_name
          FROM all_synonyms
         WHERE synonym_name = :name
           AND owner IN (:owner, 'PUBLIC')
         ORDER BY CASE owner WHEN 'PUBLIC' THEN 1 ELSE 0 END
         FETCH FIRST 1 ROWS ONLY
        """;

    private const string TableColumns = """
        SELECT c.column_id, c.column_name, c.data_type, c.data_length, c.data_precision,
               c.data_scale, c.char_used, c.char_length, c.nullable, c.data_default, m.comments
          FROM all_tab_columns c
          LEFT JOIN all_col_comments m
            ON m.owner = c.owner AND m.table_name = c.table_name AND m.column_name = c.column_name
         WHERE c.owner = :owner
           AND c.table_name = :name
         ORDER BY c.column_id
        """;

    private const string PrimaryKeyColumns = """
        SELECT kc.column_name
          FROM all_constraints k
          JOIN all_cons_columns kc
            ON kc.owner = k.owner AND kc.constraint_name = k.constraint_name
         WHERE k.constraint_type = 'P'
           AND k.owner = :owner
           AND k.table_name = :name
        """;

    private const string TableSummary = """
        SELECT (SELECT comments FROM all_tab_comments WHERE owner = :owner AND table_name = :name),
               t.num_rows,
               (SELECT object_type FROM all_objects
                 WHERE owner = :owner AND object_name = :name AND object_type IN ('TABLE', 'VIEW', 'MATERIALIZED VIEW')
                 ORDER BY CASE object_type WHEN 'MATERIALIZED VIEW' THEN 0 ELSE 1 END
                 FETCH FIRST 1 ROWS ONLY)
          FROM dual
          LEFT JOIN all_tables t ON t.owner = :owner AND t.table_name = :name
        """;

    private const string TableIndexes = """
        SELECT i.index_name, i.uniqueness,
               LISTAGG(ic.column_name, ',') WITHIN GROUP (ORDER BY ic.column_position)
          FROM all_indexes i
          JOIN all_ind_columns ic ON ic.index_owner = i.owner AND ic.index_name = i.index_name
         WHERE i.table_owner = :owner
           AND i.table_name = :name
         GROUP BY i.index_name, i.uniqueness
         ORDER BY i.index_name
        """;

    /// <summary>
    /// Chaves em volta da tabela, uma linha por coluna: as dela (<c>O</c>) e as de outras que apontam para ela
    /// (<c>I</c>). Dois ramos simples em vez de um <c>OR</c>, que as views do dicionário tratam mal.
    /// </summary>
    private const string TableRelations = """
        SELECT k.direction, k.constraint_name, k.owner, k.table_name, kc.column_name,
               r.owner, r.table_name, rc.column_name, k.delete_rule
          FROM (
                SELECT 'O' AS direction, owner, constraint_name, table_name, r_owner,
                       r_constraint_name, delete_rule
                  FROM all_constraints
                 WHERE constraint_type = 'R'
                   AND owner = :owner
                   AND table_name = :name
                UNION ALL
                SELECT 'I', c.owner, c.constraint_name, c.table_name, c.r_owner,
                       c.r_constraint_name, c.delete_rule
                  FROM all_constraints c
                  JOIN all_constraints p
                    ON p.owner = c.r_owner AND p.constraint_name = c.r_constraint_name
                 WHERE c.constraint_type = 'R'
                   AND p.constraint_type IN ('P', 'U')
                   AND p.owner = :owner
                   AND p.table_name = :name
               ) k
          JOIN all_cons_columns kc
            ON kc.owner = k.owner AND kc.constraint_name = k.constraint_name
          JOIN all_constraints r
            ON r.owner = k.r_owner AND r.constraint_name = k.r_constraint_name
          JOIN all_cons_columns rc
            ON rc.owner = r.owner AND rc.constraint_name = r.constraint_name
           AND rc.position = kc.position
         ORDER BY k.direction DESC, k.owner, k.table_name, k.constraint_name, kc.position
        """;

    /// <summary>O que o objeto usa (<c>U</c>) e quem o usa (<c>B</c>), sem os pacotes <c>STANDARD</c>.</summary>
    private const string ObjectDependencies = """
        SELECT direction, other_owner, other_name, other_type
          FROM (
                SELECT DISTINCT 'U' AS direction, referenced_owner AS other_owner,
                       referenced_name AS other_name, referenced_type AS other_type
                  FROM all_dependencies
                 WHERE owner = :owner
                   AND name = :name
                   AND NOT (referenced_owner = 'SYS'
                            AND referenced_name IN ('STANDARD', 'DBMS_STANDARD'))
                UNION
                SELECT DISTINCT 'B', owner, name, type
                  FROM all_dependencies
                 WHERE referenced_owner = :owner
                   AND referenced_name = :name
               )
         WHERE NOT (other_owner = :owner AND other_name = :name)
         ORDER BY direction DESC, other_owner, other_name, other_type
         FETCH FIRST 2000 ROWS ONLY
        """;

    private const string DdlTransforms = """
        BEGIN
            DBMS_METADATA.SET_TRANSFORM_PARAM(DBMS_METADATA.SESSION_TRANSFORM, 'SEGMENT_ATTRIBUTES', FALSE);
            DBMS_METADATA.SET_TRANSFORM_PARAM(DBMS_METADATA.SESSION_TRANSFORM, 'SQLTERMINATOR', TRUE);
            DBMS_METADATA.SET_TRANSFORM_PARAM(DBMS_METADATA.SESSION_TRANSFORM, 'PRETTY', TRUE);
        END;
        """;

    private const string ObjectDdl = "SELECT DBMS_METADATA.GET_DDL(:kind, :name, :owner) FROM dual";

    private const string Search = """
        SELECT owner, object_name, object_type, status
          FROM all_objects
         WHERE object_type IN ('TABLE', 'VIEW', 'MATERIALIZED VIEW', 'PACKAGE', 'PROCEDURE', 'FUNCTION', 'SYNONYM')
           AND object_name LIKE :pattern ESCAPE '\'
           AND secondary = 'N'
           AND object_name NOT LIKE 'BIN$%'
           {0}
         ORDER BY CASE WHEN object_name = :text THEN 0 WHEN object_name LIKE :prefix ESCAPE '\' THEN 1 ELSE 2 END,
                  LENGTH(object_name), object_name, owner
         FETCH FIRST {1} ROWS ONLY
        """;

    async Task<IReadOnlyList<string>> ICatalogReader.SchemasAsync(DbConnection connection, CancellationToken cancellationToken) =>
        await Db.QueryAsync(connection, Schemas, [], reader => reader.GetString(0), cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<SchemaObject>> ObjectsAsync(DbConnection connection, string schema, ObjectKind? kind, CancellationToken cancellationToken)
    {
        var rows = await Db.QueryAsync(
            connection,
            SchemaObjects,
            [new("owner", schema)],
            reader => KindOf(reader.GetString(1)) is { } objectKind ? new SchemaObject(schema, reader.GetString(0), objectKind, reader.Text(2) != "INVALID") : null,
            cancellationToken).ConfigureAwait(false);
        return [.. rows.OfType<SchemaObject>().Where(item => kind is null || item.Kind == kind)];
    }

    public async Task<Result<TableDetails>> TableAsync(DbConnection connection, string schema, string name, CancellationToken cancellationToken)
    {
        var details = await ReadTableAsync(connection, schema, name, cancellationToken).ConfigureAwait(false);
        if (details is not null)
            return details;

        var synonym = await Db.QueryAsync(connection, SynonymTarget, [new("owner", schema), new("name", name)], reader => (Owner: reader.GetString(0), Name: reader.GetString(1)), cancellationToken).ConfigureAwait(false);
        if (synonym is [var target] && await ReadTableAsync(connection, target.Owner, target.Name, cancellationToken).ConfigureAwait(false) is { } resolved)
            return resolved;

        return Error.NotFound($"A tabela {schema}.{name} não existe ou não está visível.", DataCodes.InvalidRequest);
    }

    private static async Task<TableDetails?> ReadTableAsync(DbConnection connection, string schema, string name, CancellationToken cancellationToken)
    {
        SqlParameter[] target = [new("owner", schema), new("name", name)];
        var keyColumns = (await Db.QueryAsync(connection, PrimaryKeyColumns, target, reader => reader.GetString(0), cancellationToken).ConfigureAwait(false)).ToHashSet(StringComparer.Ordinal);
        var columns = await Db.QueryAsync(
            connection,
            TableColumns,
            target,
            reader => new TableColumn(
                (int)(reader.Long(0) ?? 0),
                reader.GetString(1),
                OracleTypes.Declared(reader.GetString(2), (int)(reader.Long(3) ?? 0), (int?)reader.Long(4), (int?)reader.Long(5), reader.Text(6), (int)(reader.Long(7) ?? 0)),
                reader.Text(8) != "N",
                reader.Text(9)?.Trim(),
                reader.Text(10),
                keyColumns.Contains(reader.GetString(1))),
            cancellationToken).ConfigureAwait(false);
        if (columns.Count == 0)
            return null;

        var summary = (await Db.QueryAsync(connection, TableSummary, target, reader => (Comment: reader.Text(0), Rows: reader.Long(1), Type: reader.Text(2)), cancellationToken).ConfigureAwait(false)).Single();
        var indexes = await Db.QueryAsync(
            connection,
            TableIndexes,
            target,
            reader => new TableIndex(reader.GetString(0), reader.GetString(2).Split(','), reader.Text(1) == "UNIQUE"),
            cancellationToken).ConfigureAwait(false);

        var relations = await Db.QueryAsync(
            connection,
            TableRelations,
            target,
            reader => (Direction: reader.GetString(0), Name: reader.GetString(1), Owner: reader.GetString(2), Table: reader.GetString(3), Column: reader.GetString(4),
                ReferencedOwner: reader.GetString(5), ReferencedTable: reader.GetString(6), ReferencedColumn: reader.GetString(7), DeleteRule: reader.Text(8)),
            cancellationToken).ConfigureAwait(false);

        List<ForeignKey> outgoing = [];
        List<ForeignKey> incoming = [];
        foreach (var group in relations.GroupBy(row => (row.Direction, row.Owner, row.Name)))
        {
            var first = group.First();
            var key = new ForeignKey(
                first.Name,
                first.Owner,
                first.Table,
                [.. group.Select(row => row.Column)],
                first.ReferencedOwner,
                first.ReferencedTable,
                [.. group.Select(row => row.ReferencedColumn)],
                first.DeleteRule is "NO ACTION" ? null : first.DeleteRule);
            (group.Key.Direction == "O" ? outgoing : incoming).Add(key);
        }

        var kind = summary.Type switch
        {
            "VIEW" => ObjectKind.View,
            "MATERIALIZED VIEW" => ObjectKind.MaterializedView,
            _ => ObjectKind.Table,
        };
        return new TableDetails(new SchemaObject(schema, name, kind), summary.Comment, summary.Rows, columns, indexes, outgoing, incoming);
    }

    public async Task<Result<string>> DdlAsync(DbConnection connection, SchemaObject target, CancellationToken cancellationToken)
    {
        try
        {
            await Db.ExecuteAsync(connection, DdlTransforms, cancellationToken).ConfigureAwait(false);
            await using var command = Db.Command(connection, ObjectDdl, [new("kind", MetadataKind(target.Kind)), new("name", target.Name), new("owner", target.Schema)]);
            if (command is OracleCommand oracle)
            {
                oracle.BindByName = true;
                oracle.InitialLOBFetchSize = -1;
            }

            await using var cancel = Db.CancelOn(command, cancellationToken);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) && !reader.IsDBNull(0)
                ? reader.GetString(0).Trim()
                : Error.NotFound($"Não há DDL para {target.Schema}.{target.Name}.", DataCodes.InvalidRequest);
        }
        catch (OracleException exception) when (exception.Number == 31603)
        {
            return Error.NotFound($"{target.Schema}.{target.Name} não existe ou não está visível.", DataCodes.InvalidRequest);
        }
    }

    public async Task<Result<IReadOnlyList<ObjectDependency>>> DependenciesAsync(DbConnection connection, SchemaObject target, CancellationToken cancellationToken)
    {
        var rows = await Db.QueryAsync(
            connection,
            ObjectDependencies,
            [new("owner", target.Schema), new("name", target.Name)],
            reader => new ObjectDependency(reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(0) == "U"),
            cancellationToken).ConfigureAwait(false);
        return rows;
    }

    async Task<IReadOnlyList<SchemaObject>> ICatalogReader.SearchAsync(DbConnection connection, string text, string? schema, int limit, CancellationToken cancellationToken)
    {
        var upper = text.ToUpperInvariant();
        var escaped = SqlDialect.EscapeLike(upper);
        List<SqlParameter> parameters = [new("pattern", "%" + escaped + "%"), new("text", upper), new("prefix", escaped + "%")];
        var schemaFilter = string.Empty;
        if (schema is not null)
        {
            parameters.Add(new("owner", schema));
            schemaFilter = "AND owner = :owner";
        }

        var rows = await Db.QueryAsync(
            connection,
            string.Format(CultureInfo.InvariantCulture, Search, schemaFilter, Math.Clamp(limit, 1, 500)),
            parameters,
            reader => KindOf(reader.GetString(2)) is { } kind ? new SchemaObject(reader.GetString(0), reader.GetString(1), kind, reader.Text(3) != "INVALID") : null,
            cancellationToken).ConfigureAwait(false);
        return [.. rows.OfType<SchemaObject>()];
    }

    internal static ObjectKind? KindOf(string objectType) => objectType switch
    {
        "TABLE" => ObjectKind.Table,
        "VIEW" => ObjectKind.View,
        "MATERIALIZED VIEW" => ObjectKind.MaterializedView,
        "SEQUENCE" => ObjectKind.Sequence,
        "PACKAGE" => ObjectKind.Package,
        "PROCEDURE" => ObjectKind.Procedure,
        "FUNCTION" => ObjectKind.Function,
        "TRIGGER" => ObjectKind.Trigger,
        "SYNONYM" => ObjectKind.Synonym,
        "TYPE" => ObjectKind.Type,
        _ => null,
    };

    internal static string MetadataKind(ObjectKind kind) => kind switch
    {
        ObjectKind.MaterializedView => "MATERIALIZED_VIEW",
        _ => kind.ToString().ToUpperInvariant(),
    };
}