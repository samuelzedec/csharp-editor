using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Diagnostics;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;
using Csharp.Editor.Data.Engines;

namespace Csharp.Editor.Data.Sessions;

/// <summary>
/// Uma conexão aberta: três sessões, como no OraView. O console guarda a transação e o cursor; o catálogo responde
/// à árvore e ao autocomplete; a de dados serve as abas de tabela e o plano. Uma não espera a outra.
/// </summary>
internal sealed class DataConnection(string id, ConnectionProfile profile, IDatabaseEngine engine, string? password) : IAsyncDisposable
{
    private const string Savepoint = "csharp_editor_statement";

    private readonly Session _console = new(engine, profile, password, withMessages: true);
    private readonly Session _catalog = new(engine, profile, password, withMessages: false);
    private readonly Session _data = new(engine, profile, password, withMessages: false);
    private readonly KeptValues _kept = new();
    private readonly ConcurrentDictionary<(string Schema, string Table), IReadOnlyList<TableColumn>> _columns = new();

    private DbTransaction? _transaction;
    private bool _readOnlyTransaction;
    private bool _pendingWrites;
    private int _consoleGeneration;
    private Cursor? _cursor;

    public string Id => id;

    public ConnectionProfile Profile => profile;

    public IDatabaseEngine Engine => engine;

    public Task<(ServerInfo Server, string CurrentSchema)> OpenAsync(CancellationToken cancellationToken) =>
        _catalog.RunAsync(async connection =>
        {
            var server = await engine.ServerInfoAsync(connection, cancellationToken).ConfigureAwait(false);
            var schema = await engine.CurrentSchemaAsync(connection, cancellationToken).ConfigureAwait(false);
            return (server, schema);
        }, cancellationToken);

    public Task<IReadOnlyList<string>> SchemasAsync(CancellationToken cancellationToken) =>
        _catalog.RunAsync(connection => engine.Catalog.SchemasAsync(connection, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<SchemaObject>> ObjectsAsync(string schema, ObjectKind? kind, CancellationToken cancellationToken) =>
        _catalog.RunAsync(connection => engine.Catalog.ObjectsAsync(connection, schema, kind, cancellationToken), cancellationToken);

    public async Task<Result<TableDetails>> TableAsync(string schema, string name, CancellationToken cancellationToken)
    {
        var details = await _catalog.RunAsync(connection => engine.Catalog.TableAsync(connection, schema, name, cancellationToken), cancellationToken).ConfigureAwait(false);
        if (details.IsSuccess)
            _columns[(schema, name)] = details.Value.Columns;

        return details;
    }

    public Task<Result<string>> DdlAsync(SchemaObject target, CancellationToken cancellationToken) =>
        _catalog.RunAsync(connection => engine.Catalog.DdlAsync(connection, target, cancellationToken), cancellationToken);

    public Task<Result<IReadOnlyList<ObjectDependency>>> DependenciesAsync(SchemaObject target, CancellationToken cancellationToken) =>
        _catalog.RunAsync(connection => engine.Catalog.DependenciesAsync(connection, target, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<SchemaObject>> SearchAsync(string text, string? schema, int limit, CancellationToken cancellationToken) =>
        _catalog.RunAsync(connection => engine.Catalog.SearchAsync(connection, text, schema, limit, cancellationToken), cancellationToken);

    public async Task<Result<(IReadOnlyList<ResultColumn> Columns, ResultPage Page)>> TablePageAsync(TableQuery query, int offset, int pageSize, CancellationToken cancellationToken)
    {
        var columns = await ColumnsAsync(query, cancellationToken).ConfigureAwait(false);
        if (columns.IsFailure)
            return columns.Error;

        var size = Limits.PageSize(pageSize);
        var built = engine.Dialect.TablePage(query, columns.Value, offset, size);
        if (built.IsFailure)
            return built.Error;

        return await _data.RunAsync<Result<(IReadOnlyList<ResultColumn>, ResultPage)>>(async connection =>
        {
            await using var command = Db.Command(connection, built.Value.Sql, built.Value.Parameters);
            engine.Configure(command);
            await using var cancel = Db.CancelOn(command, cancellationToken);
            await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellationToken).ConfigureAwait(false);
            var resultColumns = PageReader.Columns(reader, engine.Dialect);
            var page = await PageReader.ReadAsync(reader, resultColumns, size, engine, _kept, new Lookahead(), cancellationToken).ConfigureAwait(false);
            return (resultColumns, page);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Result<long>> TableCountAsync(TableQuery query, CancellationToken cancellationToken)
    {
        var columns = await ColumnsAsync(query, cancellationToken).ConfigureAwait(false);
        if (columns.IsFailure)
            return columns.Error;

        var built = engine.Dialect.TableCount(query, columns.Value);
        if (built.IsFailure)
            return built.Error;

        return await _data.RunAsync<Result<long>>(async connection =>
            Convert.ToInt64(await Db.ScalarAsync(connection, built.Value.Sql, built.Value.Parameters, cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture),
            cancellationToken).ConfigureAwait(false);
    }

    public Task<Result<ExecutionPlan>> ExplainAsync(string sql, CancellationToken cancellationToken) =>
        _data.RunAsync(connection => engine.ExplainAsync(connection, sql, cancellationToken), cancellationToken);

    /// <summary>
    /// Consulta do Claude (ADR-0024): só uma instrução de leitura, numa transação <c>READ ONLY</c> da sessão de dados
    /// que é sempre desfeita, com no máximo <see cref="Limits.InspectRows"/> linhas. Os valores inteiros não ficam
    /// guardados para depois.
    /// </summary>
    public async Task<Result<(IReadOnlyList<ResultColumn> Columns, ResultPage Page)>> InspectAsync(string sql, int maxRows, CancellationToken cancellationToken)
    {
        var statements = SqlScript.Split(sql, engine.Kind);
        if (statements.Count != 1)
            return Error.Validation("Mande uma instrução por vez.", DataCodes.InvalidRequest);
        if (SqlScript.Classify(statements[0].Text, engine.Kind) != StatementKind.Read)
            return Error.Conflict("Só leitura: a instrução foi recusada porque pode alterar o banco.", DataCodes.WriteRefused);

        var size = Math.Clamp(maxRows, 1, Limits.InspectRows);
        return await _data.RunAsync<Result<(IReadOnlyList<ResultColumn>, ResultPage)>>(async connection =>
        {
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await Db.ExecuteAsync(connection, engine.Dialect.ReadOnlyTransaction, cancellationToken, transaction).ConfigureAwait(false);
                await using var command = Db.Command(connection, statements[0].Text, null, transaction);
                engine.Configure(command);
                await using var cancel = Db.CancelOn(command, cancellationToken);
                await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellationToken).ConfigureAwait(false);
                if (reader.FieldCount == 0)
                    return Error.Validation("A instrução não devolveu linhas.", DataCodes.InvalidRequest);

                var columns = PageReader.Columns(reader, engine.Dialect);
                var page = await PageReader.ReadAsync(reader, columns, size, engine, new KeptValues(), new Lookahead(), cancellationToken).ConfigureAwait(false);
                return (columns, page with { ValuesId = null });
            }
            catch (DbException exception)
            {
                return engine.Translate(exception, DataCodes.QueryFailed);
            }
            finally
            {
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public Result<string> ReadValue(string valuesId, int row, int column) =>
        _kept.Find(valuesId, row, column) is { } value
            ? value
            : Error.NotFound("O valor inteiro não está mais guardado. Rode a consulta de novo.", DataCodes.ResultClosed);

    /// <summary>Roda uma instrução no console, aplicando a política de acesso da conexão.</summary>
    public Task<Result<ExecutionResult>> ExecuteAsync(string sql, int pageSize, bool confirmed, CancellationToken cancellationToken) =>
        _console.RunAsync(connection => ExecuteInConsoleAsync(connection, sql, Limits.PageSize(pageSize), confirmed, cancellationToken), cancellationToken);

    public Task<Result<ResultPage>> FetchAsync(string resultId, int pageSize, CancellationToken cancellationToken) =>
        _console.RunAsync<Result<ResultPage>>(async connection =>
        {
            SyncConsoleState();
            if (_cursor is not { } cursor || cursor.Id != resultId)
                return Error.NotFound("O resultado foi fechado. Rode a consulta de novo.", DataCodes.ResultClosed);

            try
            {
                await using var cancel = Db.CancelOn(cursor.Command, cancellationToken);
                var page = await PageReader.ReadAsync(cursor.Reader, cursor.Columns, Limits.PageSize(pageSize), engine, _kept, cursor.Lookahead, cancellationToken).ConfigureAwait(false);
                if (!page.HasMore)
                    await CloseCursorAsync(connection, finished: true).ConfigureAwait(false);

                return page;
            }
            catch (DbException exception)
            {
                await CloseCursorAsync(connection, finished: false).ConfigureAwait(false);
                return engine.Translate(exception, DataCodes.QueryFailed);
            }
        }, cancellationToken);

    public Task<Result<bool>> CommitAsync(CancellationToken cancellationToken) => EndTransactionAsync(commit: true, cancellationToken);

    public Task<Result<bool>> RollbackAsync(CancellationToken cancellationToken) => EndTransactionAsync(commit: false, cancellationToken);

    public Task<bool> HasPendingTransactionAsync(CancellationToken cancellationToken) =>
        _console.RunAsync(_ =>
        {
            SyncConsoleState();
            return Task.FromResult(_pendingWrites);
        }, cancellationToken);

    private Task<Result<bool>> EndTransactionAsync(bool commit, CancellationToken cancellationToken) =>
        _console.RunAsync<Result<bool>>(async connection =>
        {
            SyncConsoleState();
            await CloseCursorAsync(connection, finished: false).ConfigureAwait(false);
            try
            {
                await FinishTransactionAsync(commit, cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (DbException exception)
            {
                return engine.Translate(exception, DataCodes.QueryFailed);
            }
        }, cancellationToken);

    private async Task<Result<ExecutionResult>> ExecuteInConsoleAsync(DbConnection connection, string sql, int pageSize, bool confirmed, CancellationToken cancellationToken)
    {
        List<string> messages = [];
        if (SyncConsoleState())
            messages.Add("A conexão caiu e foi reaberta: a transação pendente se perdeu.");

        var statements = SqlScript.Split(sql, engine.Kind);
        if (statements.Count == 0)
            return Error.Validation("Não há instrução para rodar.", DataCodes.InvalidRequest);
        if (statements.Count > 1)
            return Error.Validation("Rode uma instrução por vez; o script é enviado instrução a instrução.", DataCodes.InvalidRequest);

        var statement = statements[0].Text;
        var kind = SqlScript.Classify(statement, engine.Kind);
        if (kind == StatementKind.Write && profile.Access == AccessMode.ReadOnly)
            return Error.Conflict("Esta conexão é somente leitura: a instrução foi recusada.", DataCodes.WriteRefused);
        if (kind == StatementKind.Write && profile.Access == AccessMode.ConfirmWrites && !confirmed)
            return Error.Conflict("Esta conexão pede confirmação antes de escrever.", DataCodes.ConfirmWrite);

        await CloseCursorAsync(connection, finished: false).ConfigureAwait(false);
        ClearServerMessages();
        var stopwatch = Stopwatch.StartNew();

        if (kind == StatementKind.Transaction && EndsTransaction(statement) is { } commit)
        {
            await FinishTransactionAsync(commit, cancellationToken).ConfigureAwait(false);
            messages.Add(commit ? "Transação confirmada." : "Transação desfeita.");
            return new ExecutionResult(null, [], null, null, messages, stopwatch.Elapsed.TotalMilliseconds, _pendingWrites);
        }

        if (_transaction is null && (kind == StatementKind.Write || profile.Access == AccessMode.ReadOnly))
        {
            _transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            if (profile.Access == AccessMode.ReadOnly)
            {
                await Db.ExecuteAsync(connection, engine.Dialect.ReadOnlyTransaction, cancellationToken, _transaction).ConfigureAwait(false);
                _readOnlyTransaction = true;
            }
        }

        var savepoint = engine.NeedsStatementSavepoint && _transaction is not null;
        if (savepoint)
            await Db.ExecuteAsync(connection, $"SAVEPOINT {Savepoint}", cancellationToken, _transaction).ConfigureAwait(false);

        DbCommand? command = null;
        DbDataReader? reader = null;
        try
        {
            command = Db.Command(connection, statement, null, _transaction);
            engine.Configure(command);
            await using (Db.CancelOn(command, cancellationToken))
                reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellationToken).ConfigureAwait(false);

            string? resultId = null;
            IReadOnlyList<ResultColumn> columns = [];
            ResultPage? page = null;
            long? affected = null;
            if (reader.FieldCount > 0)
            {
                columns = PageReader.Columns(reader, engine.Dialect);
                var cursor = new Cursor(Guid.NewGuid().ToString("n"), command, reader, columns, savepoint);
                _cursor = cursor;
                (command, reader) = (null, null);
                await using (Db.CancelOn(cursor.Command, cancellationToken))
                    page = await PageReader.ReadAsync(cursor.Reader, columns, pageSize, engine, _kept, cursor.Lookahead, cancellationToken).ConfigureAwait(false);

                if (page.HasMore)
                    resultId = cursor.Id;
                else
                    await CloseCursorAsync(connection, finished: true).ConfigureAwait(false);
            }
            else
            {
                affected = reader.RecordsAffected >= 0 ? reader.RecordsAffected : null;
                await reader.DisposeAsync().ConfigureAwait(false);
                reader = null;
                if (savepoint)
                    await Db.ExecuteAsync(connection, $"RELEASE SAVEPOINT {Savepoint}", cancellationToken, _transaction).ConfigureAwait(false);
                await EndReadOnlyTransactionAsync().ConfigureAwait(false);
            }

            if (kind == StatementKind.Write)
                _pendingWrites = true;

            if (engine.CommitsImplicitly(statement) && _transaction is not null)
                await FinishTransactionAsync(commit: true, cancellationToken).ConfigureAwait(false);

            await engine.ReadMessagesAsync(connection, messages, cancellationToken).ConfigureAwait(false);
            messages.AddRange(TakeServerMessages());
            return new ExecutionResult(resultId, columns, page, affected, messages, stopwatch.Elapsed.TotalMilliseconds, _pendingWrites);
        }
        catch (DbException exception)
        {
            await UndoStatementAsync(connection, savepoint).ConfigureAwait(false);
            return engine.Translate(exception, DataCodes.QueryFailed);
        }
        catch (OperationCanceledException)
        {
            await UndoStatementAsync(connection, savepoint).ConfigureAwait(false);
            throw;
        }
        finally
        {
            if (reader is not null)
                await reader.DisposeAsync().ConfigureAwait(false);
            if (command is not null)
                await command.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Depois de um erro ou cancelamento: só a instrução é desfeita, a transação continua.</summary>
    private async Task UndoStatementAsync(DbConnection connection, bool savepoint)
    {
        if (_cursor is not null)
            await CloseCursorAsync(connection, finished: false, undo: false).ConfigureAwait(false);

        if (savepoint && connection.IsOpen())
        {
            try
            {
                await Db.ExecuteAsync(connection, $"ROLLBACK TO SAVEPOINT {Savepoint}", CancellationToken.None, _transaction).ConfigureAwait(false);
            }
            catch (DbException)
            {
            }
        }

        await EndReadOnlyTransactionAsync().ConfigureAwait(false);
    }

    /// <summary>Fecha o cursor aberto. Interrompido no meio, cancela no banco para não ler o resto à toa.</summary>
    private async Task CloseCursorAsync(DbConnection connection, bool finished, bool undo = true)
    {
        if (_cursor is not { } cursor)
            return;

        _cursor = null;
        if (!finished)
        {
            try
            {
                cursor.Command.Cancel();
            }
            catch (Exception exception) when (exception is DbException or InvalidOperationException)
            {
            }
        }

        try
        {
            await cursor.Reader.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is DbException or OperationCanceledException or InvalidOperationException)
        {
        }

        await cursor.Command.DisposeAsync().ConfigureAwait(false);
        if (cursor.Savepoint && undo && connection.IsOpen())
        {
            var sql = finished ? $"RELEASE SAVEPOINT {Savepoint}" : $"ROLLBACK TO SAVEPOINT {Savepoint}";
            try
            {
                await Db.ExecuteAsync(connection, sql, CancellationToken.None, _transaction).ConfigureAwait(false);
            }
            catch (DbException)
            {
            }
        }

        if (undo)
            await EndReadOnlyTransactionAsync().ConfigureAwait(false);
    }

    /// <summary>A transação somente leitura vale por instrução: no Oracle ela congelaria a leitura no começo.</summary>
    private async Task EndReadOnlyTransactionAsync()
    {
        if (!_readOnlyTransaction || _cursor is not null)
            return;

        await FinishTransactionAsync(commit: false, CancellationToken.None).ConfigureAwait(false);
    }

    private async Task FinishTransactionAsync(bool commit, CancellationToken cancellationToken)
    {
        if (_transaction is { } transaction)
        {
            _transaction = null;
            try
            {
                if (commit)
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                else
                    await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
            }
        }

        _readOnlyTransaction = false;
        _pendingWrites = false;
    }

    /// <summary>Verdadeiro quando a sessão do console foi reaberta e havia escrita pendente, que se perdeu.</summary>
    private bool SyncConsoleState()
    {
        if (_console.Generation == _consoleGeneration)
            return false;

        var lost = _pendingWrites;
        _consoleGeneration = _console.Generation;
        _transaction = null;
        _readOnlyTransaction = false;
        _pendingWrites = false;
        _cursor = null;
        return lost;
    }

    /// <summary><c>COMMIT</c> ou <c>ROLLBACK</c> simples viram a API do driver, que sabe da transação aberta.</summary>
    internal static bool? EndsTransaction(string statement)
    {
        var words = SqlScript.Words(statement, DatabaseKind.PostgreSql).Select(word => word.ToUpperInvariant()).ToList();
        return words switch
        {
            ["COMMIT"] or ["COMMIT", "WORK"] or ["COMMIT", "TRANSACTION"] or ["END"] or ["END", "TRANSACTION"] => true,
            ["ROLLBACK"] or ["ROLLBACK", "WORK"] or ["ROLLBACK", "TRANSACTION"] or ["ABORT"] => false,
            _ => null,
        };
    }

    private void ClearServerMessages()
    {
        if (_console.Messages is { } list)
        {
            lock (list)
                list.Clear();
        }
    }

    private List<string> TakeServerMessages()
    {
        if (_console.Messages is not { } list)
            return [];

        lock (list)
        {
            List<string> taken = [.. list];
            list.Clear();
            return taken;
        }
    }

    private async Task<Result<IReadOnlyList<TableColumn>>> ColumnsAsync(TableQuery query, CancellationToken cancellationToken)
    {
        if (_columns.TryGetValue((query.Schema, query.Table), out var cached))
            return Result<IReadOnlyList<TableColumn>>.Success(cached);

        var details = await TableAsync(query.Schema, query.Table, cancellationToken).ConfigureAwait(false);
        return details.IsSuccess ? Result<IReadOnlyList<TableColumn>>.Success(details.Value.Columns) : details.Error;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _console.IfOpenAsync(async connection =>
            {
                await CloseCursorAsync(connection, finished: false).ConfigureAwait(false);
                await FinishTransactionAsync(commit: false, CancellationToken.None).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is DbException or InvalidOperationException)
        {
        }

        await _console.DisposeAsync().ConfigureAwait(false);
        await _catalog.DisposeAsync().ConfigureAwait(false);
        await _data.DisposeAsync().ConfigureAwait(false);
    }

    private sealed class Cursor(string id, DbCommand command, DbDataReader reader, IReadOnlyList<ResultColumn> columns, bool savepoint)
    {
        public string Id => id;
        public DbCommand Command => command;
        public DbDataReader Reader => reader;
        public IReadOnlyList<ResultColumn> Columns => columns;
        public bool Savepoint => savepoint;
        public Lookahead Lookahead { get; } = new();
    }
}