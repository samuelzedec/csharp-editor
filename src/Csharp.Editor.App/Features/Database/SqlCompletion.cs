using System.Collections.Concurrent;

using Csharp.Editor.Core.Data;
using Csharp.Editor.Core.Language;
using Csharp.Editor.Protocol.Data;

namespace Csharp.Editor.App.Features.Database;

/// <summary>
/// O catálogo de uma conexão como o completar lê: cada leitura vai ao servidor uma vez e fica guardada até o
/// <see cref="Clear"/>. Leitura que falha não fica guardada, para a próxima tentar de novo.
/// </summary>
internal sealed class SqlCatalog(IDataClient client, OpenConnection connection)
{
    private readonly ConcurrentDictionary<string, Lazy<Task<object?>>> _reads = new(StringComparer.Ordinal);

    public OpenConnection Connection => connection;

    public DatabaseKind Kind => connection.Profile.Kind;

    public string CurrentSchema => connection.CurrentSchema;

    public async Task<IReadOnlyList<string>> SchemasAsync(CancellationToken cancellationToken) =>
        await ReadAsync("schemas", async () => Value(await client.SchemasAsync(connection.ConnectionId, CancellationToken.None)), cancellationToken) as IReadOnlyList<string> ?? [];

    public async Task<IReadOnlyList<SchemaObject>> ObjectsAsync(string schema, CancellationToken cancellationToken) =>
        await ReadAsync($"objects|{schema}", async () => Value(await client.ObjectsAsync(connection.ConnectionId, schema, null, CancellationToken.None)), cancellationToken) as IReadOnlyList<SchemaObject> ?? [];

    public async Task<TableDetails?> TableAsync(string schema, string name, CancellationToken cancellationToken) =>
        await ReadAsync($"table|{schema}|{name}", async () => Value(await client.TableAsync(connection.ConnectionId, schema, name, CancellationToken.None)), cancellationToken) as TableDetails;

    public void Clear() => _reads.Clear();

    private static object? Value<T>(Csharp.Editor.Core.Common.Result<T> result) => result.IsSuccess ? result.Value : null;

    private async Task<object?> ReadAsync(string key, Func<Task<object?>> read, CancellationToken cancellationToken)
    {
        var entry = _reads.GetOrAdd(key, _ => new Lazy<Task<object?>>(read));
        var value = await entry.Value.WaitAsync(cancellationToken);
        if (value is null)
            _reads.TryRemove(new KeyValuePair<string, Lazy<Task<object?>>>(key, entry));

        return value;
    }
}

/// <summary>
/// Completar do console SQL, portado do OraView: tabelas onde só cabe tabela, colunas das tabelas da instrução,
/// <c>apelido.</c> e <c>schema.</c>, a condição do <c>JOIN</c> pelas chaves estrangeiras e palavras-chave.
/// </summary>
internal static class SqlCompletion
{
    private static readonly HashSet<ObjectKind> WithColumns = [ObjectKind.Table, ObjectKind.View, ObjectKind.MaterializedView, ObjectKind.Synonym];

    private static readonly HashSet<ObjectKind> NamedInSql = [.. WithColumns, ObjectKind.Sequence, ObjectKind.Package, ObjectKind.Procedure, ObjectKind.Function];

    private static readonly string[] CommonKeywords =
    [
        "SELECT", "FROM", "WHERE", "AND", "OR", "NOT", "NULL", "IS", "IN", "EXISTS", "BETWEEN", "LIKE", "JOIN", "INNER",
        "LEFT", "RIGHT", "FULL", "OUTER", "CROSS", "ON", "USING", "GROUP", "BY", "ORDER", "HAVING", "UNION", "ALL",
        "DISTINCT", "AS", "CASE", "WHEN", "THEN", "ELSE", "END", "INSERT", "INTO", "VALUES", "UPDATE", "SET", "DELETE",
        "WITH", "ASC", "DESC", "COUNT", "SUM", "AVG", "MIN", "MAX", "COALESCE", "CAST", "OFFSET", "FETCH", "FIRST",
        "ROWS", "ONLY", "COMMIT", "ROLLBACK",
    ];

    private static readonly string[] OracleKeywords = ["NVL", "ROWNUM", "SYSDATE", "SYSTIMESTAMP", "DUAL", "DECODE", "TO_CHAR", "TO_DATE", "MINUS", "BEGIN", "DECLARE", "EXCEPTION"];

    private static readonly string[] PostgresKeywords = ["ILIKE", "LIMIT", "RETURNING", "NOW", "INTERVAL", "EXPLAIN", "ANALYZE", "TRUE", "FALSE"];

    /// <summary>Monta a lista para o cursor em <paramref name="offset"/>.</summary>
    /// <param name="explicitRequest">Pedido pelo atalho: um nome vazio também completa.</param>
    public static async Task<CompletionList> CompleteAsync(string text, int offset, bool explicitRequest, SqlCatalog catalog, CancellationToken cancellationToken)
    {
        var kind = catalog.Kind;
        var tokens = SqlContext.Tokenize(text);
        if (SqlContext.Scope(tokens, offset, kind) is not { } scope)
            return CompletionList.Empty;

        var joined = SqlContext.JoinedBefore(tokens, scope.From, kind);
        if (!scope.IsMember && scope.Typed.Length == 0 && !explicitRequest && joined is null)
            return CompletionList.Empty;

        var references = SqlContext.TableReferences(SqlContext.StatementTokens(tokens, offset), kind);
        var options = new List<(CompletionEntry Entry, int Boost)>();
        if (scope.IsMember)
        {
            options.AddRange(await Guarded(MemberOptionsAsync(catalog, scope, references, cancellationToken)));
        }
        else
        {
            if (joined is not null)
            {
                var sample = tokens.Last(token => token.End <= scope.From && token.Kind != SqlTokenKind.Comment).Text;
                options.AddRange(await Guarded(JoinOptionsAsync(catalog, joined, references, sample, cancellationToken)));
            }

            options.AddRange(await Guarded(NameOptionsAsync(catalog, scope, references, cancellationToken)));
            if (!scope.TablesOnly)
                options.AddRange(Keywords(kind, scope.Typed));
        }

        var entries = options
            .Select((option, index) => (option.Entry, option.Boost, index))
            .OrderByDescending(option => option.Boost)
            .ThenBy(option => option.index)
            .Select(option => option.Entry)
            .DistinctBy(entry => (entry.Label, entry.Kind))
            .ToList();
        return new CompletionList(entries, IsIncomplete: false);
    }

    /// <summary>Uma leitura que falha (conexão fechada, objeto sumiu) não completa nada, sem atrapalhar a digitação.</summary>
    private static async Task<IReadOnlyList<(CompletionEntry, int)>> Guarded(Task<IReadOnlyList<(CompletionEntry, int)>> options)
    {
        try
        {
            return await options;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [];
        }
    }

    private static async Task<IReadOnlyList<(CompletionEntry, int)>> MemberOptionsAsync(
        SqlCatalog catalog, SqlCompletionScope scope, IReadOnlyList<TableReference> references, CancellationToken cancellationToken)
    {
        var kind = catalog.Kind;
        var typed = scope.Typed;
        var first = scope.Path[0];
        if (scope.Path.Count > 1)
            return Columns(await catalog.TableAsync(first, scope.Path[1], cancellationToken), typed, kind, table: null);

        var reference = references.FirstOrDefault(candidate => (candidate.Alias ?? candidate.Name) == first || candidate.Name == first);
        if (reference is not null)
            return Columns(await catalog.TableAsync(reference.Owner ?? catalog.CurrentSchema, reference.Name, cancellationToken), typed, kind, table: null);

        var schemas = await catalog.SchemasAsync(cancellationToken);
        if (schemas.Contains(first, StringComparer.Ordinal))
        {
            var objects = await catalog.ObjectsAsync(first, cancellationToken);
            return [.. objects.Where(target => NamedInSql.Contains(target.Kind)).Select(target => Object(target, typed, kind, boost: 0))];
        }

        var own = (await catalog.ObjectsAsync(catalog.CurrentSchema, cancellationToken)).FirstOrDefault(target => target.Name == first);
        if (own?.Kind == ObjectKind.Sequence)
        {
            string[] pseudo = kind == DatabaseKind.Oracle ? ["NEXTVAL", "CURRVAL"] : [];
            return [.. pseudo.Select(name => (new CompletionEntry(name, CompletionKind.Field, InsertText: SqlContext.Insertion(name, typed, DatabaseKind.Oracle)), 2))];
        }

        return Columns(await catalog.TableAsync(catalog.CurrentSchema, first, cancellationToken), typed, kind, table: null);
    }

    private static async Task<IReadOnlyList<(CompletionEntry, int)>> NameOptionsAsync(
        SqlCatalog catalog, SqlCompletionScope scope, IReadOnlyList<TableReference> references, CancellationToken cancellationToken)
    {
        var kind = catalog.Kind;
        var typed = scope.Typed;
        var objects = await catalog.ObjectsAsync(catalog.CurrentSchema, cancellationToken);
        var schemas = await catalog.SchemasAsync(cancellationToken);
        if (scope.TablesOnly)
        {
            return
            [
                .. objects.Where(target => WithColumns.Contains(target.Kind)).Select(target => Object(target, typed, kind, boost: 1)),
                .. schemas.Select(schema => Schema(schema, typed, kind)),
            ];
        }

        var options = new List<(CompletionEntry, int)>();
        foreach (var reference in references)
        {
            var table = await catalog.TableAsync(reference.Owner ?? catalog.CurrentSchema, reference.Name, cancellationToken);
            options.AddRange(Columns(table, typed, kind, reference.Alias ?? reference.Name));
        }

        options.AddRange(references
            .Where(reference => reference.Alias is not null)
            .Select(reference => (new CompletionEntry(reference.Alias!, CompletionKind.Variable, reference.Name, InsertText: SqlContext.Insertion(reference.Alias!, typed, kind)), 1)));
        options.AddRange(objects.Where(target => NamedInSql.Contains(target.Kind)).Select(target => Object(target, typed, kind, boost: 0)));
        options.AddRange(schemas.Select(schema => Schema(schema, typed, kind)));
        return options;
    }

    /// <summary>Depois de <c>JOIN t ON</c>: as condições pelas chaves entre <c>t</c> e as outras tabelas da instrução.</summary>
    private static async Task<IReadOnlyList<(CompletionEntry, int)>> JoinOptionsAsync(
        SqlCatalog catalog, TableReference joined, IReadOnlyList<TableReference> references, string sample, CancellationToken cancellationToken)
    {
        var kind = catalog.Kind;
        var details = await catalog.TableAsync(joined.Owner ?? catalog.CurrentSchema, joined.Name, cancellationToken);
        if (details is null)
            return [];

        var target = (Schema: joined.Owner ?? catalog.CurrentSchema, Table: joined.Name, Qualifier: joined.Alias ?? joined.Name);
        var options = new List<(CompletionEntry, int)>();
        foreach (var reference in references.Where(reference => reference != joined))
        {
            var other = (Schema: reference.Owner ?? catalog.CurrentSchema, Table: reference.Name, Qualifier: reference.Alias ?? reference.Name);
            foreach (var key in details.Outgoing.Where(key => key.ReferencedSchema == other.Schema && key.ReferencedTable == other.Table))
                options.Add(Join(key, Condition(key, target.Qualifier, other.Qualifier, sample, kind)));

            foreach (var key in details.Incoming.Where(key => key.Schema == other.Schema && key.Table == other.Table))
                options.Add(Join(key, Condition(key, other.Qualifier, target.Qualifier, sample, kind)));
        }

        return options;

        static (CompletionEntry, int) Join(ForeignKey key, string text) =>
            (new CompletionEntry(text, CompletionKind.Snippet, $"pela chave {key.Name}"), 5);
    }

    /// <summary><c>filha.a = pai.x AND filha.b = pai.y</c>, na caixa em que o <c>ON</c> foi escrito.</summary>
    private static string Condition(ForeignKey key, string child, string parent, string sample, DatabaseKind kind)
    {
        string Name(string text) => SqlContext.Insertion(text, sample, kind);
        var and = SqlContext.Keyword("AND", sample);
        return string.Join(
            $" {and} ",
            key.Columns.Select((column, at) => $"{Name(child)}.{Name(column)} = {Name(parent)}.{Name(at < key.ReferencedColumns.Count ? key.ReferencedColumns[at] : string.Empty)}"));
    }

    private static IReadOnlyList<(CompletionEntry, int)> Columns(TableDetails? details, string typed, DatabaseKind kind, string? table) =>
        details is null
            ? []
            : [.. details.Columns.Select(column => (new CompletionEntry(
                column.Name,
                CompletionKind.Field,
                column.DataType,
                Info(table, column.Comment),
                SqlContext.Insertion(column.Name, typed, kind)), 2))];

    private static string? Info(string? table, string? comment) =>
        (table, comment) switch
        {
            (null, null or "") => null,
            (_, null or "") => table,
            (null, _) => comment,
            _ => $"{table}: {comment}",
        };

    private static (CompletionEntry, int) Object(SchemaObject target, string typed, DatabaseKind kind, int boost) =>
        (new CompletionEntry(target.Name, IconFor(target.Kind), Singular(target.Kind), InsertText: SqlContext.Insertion(target.Name, typed, kind)), boost);

    private static (CompletionEntry, int) Schema(string schema, string typed, DatabaseKind kind) =>
        (new CompletionEntry(schema, CompletionKind.Module, "schema", InsertText: SqlContext.Insertion(schema, typed, kind)), -1);

    private static IEnumerable<(CompletionEntry, int)> Keywords(DatabaseKind kind, string typed) =>
        CommonKeywords
            .Concat(kind == DatabaseKind.Oracle ? OracleKeywords : PostgresKeywords)
            .Select(keyword => (new CompletionEntry(keyword, CompletionKind.Keyword, InsertText: SqlContext.Keyword(keyword, typed)), -2));

    private static CompletionKind IconFor(ObjectKind kind) => kind switch
    {
        ObjectKind.Table => CompletionKind.Class,
        ObjectKind.View or ObjectKind.MaterializedView => CompletionKind.Interface,
        ObjectKind.Synonym => CompletionKind.Reference,
        ObjectKind.Sequence => CompletionKind.Value,
        ObjectKind.Package => CompletionKind.Module,
        ObjectKind.Procedure or ObjectKind.Function => CompletionKind.Function,
        _ => CompletionKind.Text,
    };

    private static string Singular(ObjectKind kind) => kind switch
    {
        ObjectKind.Table => "tabela",
        ObjectKind.View => "view",
        ObjectKind.MaterializedView => "view materializada",
        ObjectKind.Sequence => "sequência",
        ObjectKind.Package => "package",
        ObjectKind.Procedure => "procedure",
        ObjectKind.Function => "função",
        ObjectKind.Trigger => "trigger",
        ObjectKind.Synonym => "sinônimo",
        _ => "tipo",
    };
}