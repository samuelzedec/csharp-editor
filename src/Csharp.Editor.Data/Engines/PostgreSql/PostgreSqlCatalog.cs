using System.Data.Common;
using System.Globalization;
using System.Text;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;

namespace Csharp.Editor.Data.Engines.PostgreSql;

/// <summary>Catálogo do PostgreSQL pelas tabelas <c>pg_catalog</c>; todo valor da pessoa vai em bind.</summary>
internal sealed class PostgreSqlCatalog : ICatalogReader
{
    private const string Schemas = """
        SELECT nspname
          FROM pg_namespace
         WHERE nspname NOT LIKE 'pg\_%'
           AND nspname <> 'information_schema'
           AND has_schema_privilege(oid, 'USAGE')
         ORDER BY nspname
        """;

    private const string Objects = """
        SELECT c.relname,
               CASE c.relkind WHEN 'v' THEN 'View' WHEN 'm' THEN 'MaterializedView' WHEN 'S' THEN 'Sequence' ELSE 'Table' END
          FROM pg_class c
          JOIN pg_namespace n ON n.oid = c.relnamespace
         WHERE n.nspname = @schema
           AND c.relkind IN ('r', 'p', 'v', 'm', 'S')
           AND NOT c.relispartition
        UNION
        SELECT p.proname, CASE p.prokind WHEN 'p' THEN 'Procedure' ELSE 'Function' END
          FROM pg_proc p
          JOIN pg_namespace n ON n.oid = p.pronamespace
         WHERE n.nspname = @schema
           AND p.prokind IN ('f', 'p')
           AND NOT EXISTS (SELECT 1 FROM pg_depend d WHERE d.objid = p.oid AND d.deptype = 'e')
        UNION
        SELECT t.tgname, 'Trigger'
          FROM pg_trigger t
          JOIN pg_class c ON c.oid = t.tgrelid
          JOIN pg_namespace n ON n.oid = c.relnamespace
         WHERE n.nspname = @schema
           AND NOT t.tgisinternal
        UNION
        SELECT t.typname, 'Type'
          FROM pg_type t
          JOIN pg_namespace n ON n.oid = t.typnamespace
         WHERE n.nspname = @schema
           AND (t.typtype IN ('e', 'd')
                OR (t.typtype = 'c' AND EXISTS (SELECT 1 FROM pg_class c WHERE c.oid = t.typrelid AND c.relkind = 'c')))
         ORDER BY 1
        """;

    private const string Columns = """
        SELECT a.attnum, a.attname, format_type(a.atttypid, a.atttypmod), NOT a.attnotnull,
               pg_get_expr(d.adbin, d.adrelid), col_description(a.attrelid, a.attnum),
               EXISTS (SELECT 1 FROM pg_index i WHERE i.indrelid = a.attrelid AND i.indisprimary AND a.attnum = ANY (i.indkey))
          FROM pg_attribute a
          JOIN pg_class c ON c.oid = a.attrelid
          JOIN pg_namespace n ON n.oid = c.relnamespace
          LEFT JOIN pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
         WHERE n.nspname = @schema
           AND c.relname = @name
           AND c.relkind IN ('r', 'p', 'v', 'm', 'f')
           AND a.attnum > 0
           AND NOT a.attisdropped
         ORDER BY a.attnum
        """;

    private const string Summary = """
        SELECT obj_description(c.oid, 'pg_class'), c.reltuples::bigint,
               CASE c.relkind WHEN 'v' THEN 'View' WHEN 'm' THEN 'MaterializedView' ELSE 'Table' END
          FROM pg_class c
          JOIN pg_namespace n ON n.oid = c.relnamespace
         WHERE n.nspname = @schema
           AND c.relname = @name
        """;

    private const string Indexes = """
        SELECT ic.relname, i.indisunique,
               ARRAY(SELECT pg_get_indexdef(i.indexrelid, k, true) FROM generate_series(1, i.indnkeyatts) k ORDER BY k)
          FROM pg_index i
          JOIN pg_class ic ON ic.oid = i.indexrelid
          JOIN pg_class c ON c.oid = i.indrelid
          JOIN pg_namespace n ON n.oid = c.relnamespace
         WHERE n.nspname = @schema
           AND c.relname = @name
         ORDER BY ic.relname
        """;

    private const string ForeignKeys = """
        SELECT con.conname, sn.nspname, sc.relname, tn.nspname, tc.relname,
               ARRAY(SELECT a.attname FROM unnest(con.conkey) WITH ORDINALITY k(num, pos)
                       JOIN pg_attribute a ON a.attrelid = con.conrelid AND a.attnum = k.num ORDER BY k.pos),
               ARRAY(SELECT a.attname FROM unnest(con.confkey) WITH ORDINALITY k(num, pos)
                       JOIN pg_attribute a ON a.attrelid = con.confrelid AND a.attnum = k.num ORDER BY k.pos),
               con.confdeltype::text
          FROM pg_constraint con
          JOIN pg_class sc ON sc.oid = con.conrelid
          JOIN pg_namespace sn ON sn.oid = sc.relnamespace
          JOIN pg_class tc ON tc.oid = con.confrelid
          JOIN pg_namespace tn ON tn.oid = tc.relnamespace
         WHERE con.contype = 'f'
           AND ((sn.nspname = @schema AND sc.relname = @name) OR (tn.nspname = @schema AND tc.relname = @name))
         ORDER BY sn.nspname, sc.relname, con.conname
        """;

    private const string Constraints = """
        SELECT conname, pg_get_constraintdef(oid, true)
          FROM pg_constraint
         WHERE conrelid = to_regclass(@qualified)
         ORDER BY CASE contype WHEN 'p' THEN 0 WHEN 'u' THEN 1 WHEN 'f' THEN 2 ELSE 3 END, conname
        """;

    private const string LooseIndexes = """
        SELECT pg_get_indexdef(i.indexrelid)
          FROM pg_index i
         WHERE i.indrelid = to_regclass(@qualified)
           AND NOT EXISTS (SELECT 1 FROM pg_constraint c WHERE c.conindid = i.indexrelid AND c.conrelid = i.indrelid)
         ORDER BY 1
        """;

    private const string Search = """
        SELECT * FROM (
        SELECT n.nspname, c.relname,
               CASE c.relkind WHEN 'v' THEN 'View' WHEN 'm' THEN 'MaterializedView' ELSE 'Table' END
          FROM pg_class c
          JOIN pg_namespace n ON n.oid = c.relnamespace
         WHERE c.relkind IN ('r', 'p', 'v', 'm')
           AND NOT c.relispartition
           AND c.relname ILIKE @pattern ESCAPE '\'
           AND n.nspname NOT LIKE 'pg\_%'
           AND n.nspname <> 'information_schema'
           {0}
        UNION ALL
        SELECT n.nspname, p.proname, CASE p.prokind WHEN 'p' THEN 'Procedure' ELSE 'Function' END
          FROM pg_proc p
          JOIN pg_namespace n ON n.oid = p.pronamespace
         WHERE p.prokind IN ('f', 'p')
           AND p.proname ILIKE @pattern ESCAPE '\'
           AND n.nspname NOT LIKE 'pg\_%'
           AND n.nspname <> 'information_schema'
           {0}
        ) o (schema_name, object_name, kind)
         ORDER BY lower(object_name) = lower(@text) DESC, object_name ILIKE @prefix ESCAPE '\' DESC, length(object_name), object_name, schema_name
         LIMIT {1}
        """;

    async Task<IReadOnlyList<string>> ICatalogReader.SchemasAsync(DbConnection connection, CancellationToken cancellationToken) =>
        await Db.QueryAsync(connection, Schemas, [], reader => reader.GetString(0), cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<SchemaObject>> ObjectsAsync(DbConnection connection, string schema, ObjectKind? kind, CancellationToken cancellationToken)
    {
        var rows = await Db.QueryAsync(
            connection,
            Objects,
            [new("schema", schema)],
            reader => new SchemaObject(schema, reader.GetString(0), Enum.Parse<ObjectKind>(reader.GetString(1))),
            cancellationToken).ConfigureAwait(false);
        return kind is null ? rows : [.. rows.Where(item => item.Kind == kind)];
    }

    public async Task<Result<TableDetails>> TableAsync(DbConnection connection, string schema, string name, CancellationToken cancellationToken)
    {
        SqlParameter[] target = [new("schema", schema), new("name", name)];
        var columns = await Db.QueryAsync(
            connection,
            Columns,
            target,
            reader => new TableColumn(reader.GetInt16(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3), reader.Text(4), reader.Text(5), reader.GetBoolean(6)),
            cancellationToken).ConfigureAwait(false);
        if (columns.Count == 0)
            return Error.NotFound($"A tabela {schema}.{name} não existe ou não está visível.", DataCodes.InvalidRequest);

        var summary = (await Db.QueryAsync(
            connection,
            Summary,
            target,
            reader => (Comment: reader.Text(0), Rows: reader.Long(1), Kind: Enum.Parse<ObjectKind>(reader.GetString(2))),
            cancellationToken).ConfigureAwait(false)).Single();

        var indexes = await Db.QueryAsync(
            connection,
            Indexes,
            target,
            reader => new TableIndex(reader.GetString(0), reader.GetFieldValue<string[]>(2), reader.GetBoolean(1)),
            cancellationToken).ConfigureAwait(false);

        var keys = await Db.QueryAsync(
            connection,
            ForeignKeys,
            target,
            reader => new ForeignKey(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetFieldValue<string[]>(5),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetFieldValue<string[]>(6),
                OnDelete(reader.GetString(7))),
            cancellationToken).ConfigureAwait(false);

        return new TableDetails(
            new SchemaObject(schema, name, summary.Kind),
            summary.Comment,
            summary.Rows is >= 0 ? summary.Rows : null,
            columns,
            indexes,
            [.. keys.Where(key => key.Schema == schema && key.Table == name)],
            [.. keys.Where(key => key.ReferencedSchema == schema && key.ReferencedTable == name)]);
    }

    public async Task<Result<string>> DdlAsync(DbConnection connection, SchemaObject target, CancellationToken cancellationToken)
    {
        var qualified = $"{Quote(target.Schema)}.{Quote(target.Name)}";
        SqlParameter[] parameters = [new("schema", target.Schema), new("name", target.Name), new("qualified", qualified)];
        string? ddl = target.Kind switch
        {
            ObjectKind.Table => await TableDdlAsync(connection, target, qualified, cancellationToken).ConfigureAwait(false),
            ObjectKind.View => await Scalar("SELECT 'CREATE OR REPLACE VIEW ' || @qualified || E' AS\\n' || pg_get_viewdef(to_regclass(@qualified), true)").ConfigureAwait(false),
            ObjectKind.MaterializedView => await Scalar("SELECT 'CREATE MATERIALIZED VIEW ' || @qualified || E' AS\\n' || pg_get_viewdef(to_regclass(@qualified), true)").ConfigureAwait(false),
            ObjectKind.Sequence => await Scalar("""
                SELECT format(E'CREATE SEQUENCE %s\n    AS %s\n    START WITH %s\n    INCREMENT BY %s\n    MINVALUE %s\n    MAXVALUE %s\n    CACHE %s%s;',
                              @qualified, data_type, start_value, increment_by, min_value, max_value, cache_size, CASE WHEN cycle THEN E'\n    CYCLE' ELSE '' END)
                  FROM pg_sequences WHERE schemaname = @schema AND sequencename = @name
                """).ConfigureAwait(false),
            ObjectKind.Function or ObjectKind.Procedure => await Scalar("""
                SELECT string_agg(pg_get_functiondef(p.oid) || ';', E'\n\n' ORDER BY p.oid)
                  FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
                 WHERE n.nspname = @schema AND p.proname = @name AND p.prokind IN ('f', 'p')
                """).ConfigureAwait(false),
            ObjectKind.Trigger => await Scalar("""
                SELECT string_agg(pg_get_triggerdef(t.oid, true) || ';', E'\n\n' ORDER BY c.relname)
                  FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid JOIN pg_namespace n ON n.oid = c.relnamespace
                 WHERE n.nspname = @schema AND t.tgname = @name AND NOT t.tgisinternal
                """).ConfigureAwait(false),
            ObjectKind.Type => await Scalar("""
                SELECT CASE t.typtype
                         WHEN 'e' THEN format('CREATE TYPE %s AS ENUM (%s);', @qualified,
                                              (SELECT string_agg(quote_literal(e.enumlabel), ', ' ORDER BY e.enumsortorder) FROM pg_enum e WHERE e.enumtypid = t.oid))
                         WHEN 'd' THEN format('CREATE DOMAIN %s AS %s%s%s%s;', @qualified, format_type(t.typbasetype, t.typtypmod),
                                              CASE WHEN t.typnotnull THEN ' NOT NULL' ELSE '' END,
                                              COALESCE(' DEFAULT ' || t.typdefault, ''),
                                              COALESCE((SELECT string_agg(' ' || pg_get_constraintdef(c.oid, true), '') FROM pg_constraint c WHERE c.contypid = t.oid), ''))
                         ELSE format(E'CREATE TYPE %s AS (\n%s\n);', @qualified,
                                     (SELECT string_agg('    ' || quote_ident(a.attname) || ' ' || format_type(a.atttypid, a.atttypmod), E',\n' ORDER BY a.attnum)
                                        FROM pg_attribute a WHERE a.attrelid = t.typrelid AND a.attnum > 0 AND NOT a.attisdropped))
                       END
                  FROM pg_type t JOIN pg_namespace n ON n.oid = t.typnamespace
                 WHERE n.nspname = @schema AND t.typname = @name
                """).ConfigureAwait(false),
            _ => null,
        };

        return ddl is null
            ? Error.NotFound($"Não há DDL para {target.Schema}.{target.Name}.", DataCodes.InvalidRequest)
            : ddl;

        async Task<string?> Scalar(string sql) =>
            await Db.ScalarAsync(connection, sql, parameters, cancellationToken).ConfigureAwait(false) as string;
    }

    public Task<Result<IReadOnlyList<ObjectDependency>>> DependenciesAsync(DbConnection connection, SchemaObject target, CancellationToken cancellationToken) =>
        Task.FromResult<Result<IReadOnlyList<ObjectDependency>>>(Error.Validation("O PostgreSQL ainda não mostra dependências.", DataCodes.NotSupported));

    async Task<IReadOnlyList<SchemaObject>> ICatalogReader.SearchAsync(DbConnection connection, string text, string? schema, int limit, CancellationToken cancellationToken)
    {
        var escaped = SqlDialect.EscapeLike(text);
        List<SqlParameter> parameters = [new("pattern", "%" + escaped + "%"), new("prefix", escaped + "%"), new("text", text)];
        var schemaFilter = string.Empty;
        if (schema is not null)
        {
            parameters.Add(new("schema", schema));
            schemaFilter = "AND n.nspname = @schema";
        }

        var rows = await Db.QueryAsync(
            connection,
            string.Format(CultureInfo.InvariantCulture, Search, schemaFilter, Math.Clamp(limit, 1, 500)),
            parameters,
            reader => new SchemaObject(reader.GetString(0), reader.GetString(1), Enum.Parse<ObjectKind>(reader.GetString(2))),
            cancellationToken).ConfigureAwait(false);
        return SearchRanking.Rank(rows, text, limit);
    }

    private static async Task<string?> TableDdlAsync(DbConnection connection, SchemaObject target, string qualified, CancellationToken cancellationToken)
    {
        SqlParameter[] parameters = [new("schema", target.Schema), new("name", target.Name), new("qualified", qualified)];
        var columns = await Db.QueryAsync(
            connection,
            Columns,
            parameters,
            reader => (Name: reader.GetString(1), Type: reader.GetString(2), Nullable: reader.GetBoolean(3), Default: reader.Text(4)),
            cancellationToken).ConfigureAwait(false);
        if (columns.Count == 0)
            return null;

        var constraints = await Db.QueryAsync(connection, Constraints, parameters, reader => (Name: reader.GetString(0), Definition: reader.GetString(1)), cancellationToken).ConfigureAwait(false);
        var indexes = await Db.QueryAsync(connection, LooseIndexes, parameters, reader => reader.GetString(0), cancellationToken).ConfigureAwait(false);

        List<string> lines = [.. columns.Select(column =>
            $"    {Quote(column.Name)} {column.Type}{(column.Nullable ? string.Empty : " NOT NULL")}{(column.Default is { } value ? " DEFAULT " + value : string.Empty)}")];
        lines.AddRange(constraints.Select(constraint => $"    CONSTRAINT {Quote(constraint.Name)} {constraint.Definition}"));

        var ddl = new StringBuilder();
        ddl.Append(CultureInfo.InvariantCulture, $"CREATE TABLE {qualified} (\n").AppendJoin(",\n", lines).Append("\n);");
        foreach (var index in indexes)
            ddl.Append("\n\n").Append(index).Append(';');

        return ddl.ToString();
    }

    private static string? OnDelete(string code) => code switch
    {
        "c" => "CASCADE",
        "n" => "SET NULL",
        "d" => "SET DEFAULT",
        "r" => "RESTRICT",
        _ => null,
    };

    private static string Quote(string identifier) => '"' + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + '"';
}

/// <summary>Ordem da busca de objetos: nome igual, depois começo do nome, depois o resto, os mais curtos primeiro.</summary>
internal static class SearchRanking
{
    public static IReadOnlyList<SchemaObject> Rank(IEnumerable<SchemaObject> items, string text, int limit) =>
        [.. items
            .DistinctBy(item => (item.Schema, item.Name, item.Kind))
            .OrderBy(item => item.Name.Equals(text, StringComparison.OrdinalIgnoreCase) ? 0 : item.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .ThenBy(item => item.Name.Length)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Schema, StringComparer.Ordinal)
            .Take(Math.Clamp(limit, 1, 500))];
}