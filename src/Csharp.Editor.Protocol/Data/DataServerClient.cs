using System.Diagnostics;
using System.Text.Json.Serialization.Metadata;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;
using Csharp.Editor.Protocol.JsonRpc;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.Protocol.Data;

/// <summary>O que a IDE pede ao servidor de dados. Toda falha esperada volta como <see cref="Result"/>.</summary>
public interface IDataClient
{
    Task<Result<ServerInfo>> TestAsync(ConnectionProfile profile, string? password, CancellationToken cancellationToken);

    Task<Result<bool>> UnlockAsync(string profileId, string password, bool remember, CancellationToken cancellationToken);

    /// <summary>Esquece a senha do perfil, no cofre e nesta execução.</summary>
    Task<Result<bool>> ForgetAsync(string profileId, CancellationToken cancellationToken);

    Task<Result<OpenResult>> OpenAsync(ConnectionProfile profile, CancellationToken cancellationToken);

    Task<Result<bool>> CloseAsync(string connectionId, CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<string>>> SchemasAsync(string connectionId, CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<SchemaObject>>> ObjectsAsync(string connectionId, string schema, ObjectKind? kind, CancellationToken cancellationToken);

    Task<Result<TableDetails>> TableAsync(string connectionId, string schema, string name, CancellationToken cancellationToken);

    Task<Result<string>> DdlAsync(string connectionId, SchemaObject target, CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<ObjectDependency>>> DependenciesAsync(string connectionId, SchemaObject target, CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<SchemaObject>>> SearchAsync(string connectionId, string text, string? schema, int limit, CancellationToken cancellationToken);

    Task<Result<TablePage>> TablePageAsync(string connectionId, TableQuery query, int offset, int pageSize, CancellationToken cancellationToken);

    Task<Result<long>> TableCountAsync(string connectionId, TableQuery query, CancellationToken cancellationToken);

    Task<Result<ExecutionResult>> ExecuteAsync(string connectionId, string sql, int pageSize, bool confirmed, CancellationToken cancellationToken);

    Task<Result<ResultPage>> FetchAsync(string connectionId, string resultId, int pageSize, CancellationToken cancellationToken);

    Task<Result<bool>> CommitAsync(string connectionId, CancellationToken cancellationToken);

    Task<Result<bool>> RollbackAsync(string connectionId, CancellationToken cancellationToken);

    Task<Result<bool>> TransactionStatusAsync(string connectionId, CancellationToken cancellationToken);

    Task<Result<ExecutionPlan>> ExplainAsync(string connectionId, string sql, CancellationToken cancellationToken);

    /// <summary>Lê com a garantia de só leitura do servidor: recusa escrita, desfaz a transação e corta em <paramref name="maxRows"/> (no máximo 50).</summary>
    Task<Result<TablePage>> InspectAsync(string connectionId, string sql, int maxRows, CancellationToken cancellationToken);

    /// <summary>O valor inteiro de uma célula que veio cortada, enquanto a página ainda está guardada no servidor.</summary>
    Task<Result<string>> ReadValueAsync(string connectionId, string valuesId, int row, int column, CancellationToken cancellationToken);
}

/// <summary>
/// Cliente do servidor de dados (ADR-0019). Sobe o processo no primeiro pedido e de novo se ele cair; as
/// conexões abertas no processo anterior deixam de existir e voltam como <see cref="DataCodes.UnknownConnection"/>.
/// </summary>
public sealed partial class DataServerClient(DataServerOptions options, ILoggerFactory loggerFactory) : IDataClient, IAsyncDisposable, IDisposable
{
    private readonly ILogger _logger = loggerFactory.CreateLogger<DataServerClient>();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _disposed;
    private Process? _process;
    private JsonRpcConnection? _connection;

    /// <summary>O processo subiu de novo: conexões abertas antes precisam ser reabertas.</summary>
    public event Action? Restarted;

    public IReadOnlyList<EngineCapabilities> Engines { get; private set; } = [];

    private static DataJsonContext Json => DataJsonContext.Default;

    public Task<Result<ServerInfo>> TestAsync(ConnectionProfile profile, string? password, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.TestConnection, new TestConnectionParams(profile, password), Json.TestConnectionParams, Json.DataReplyServerInfo, cancellationToken);

    public Task<Result<bool>> UnlockAsync(string profileId, string password, bool remember, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.Unlock, new UnlockParams(profileId, password, remember), Json.UnlockParams, Json.DataReplyBoolean, cancellationToken);

    public Task<Result<bool>> ForgetAsync(string profileId, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.Forget, new ProfileParams(profileId), Json.ProfileParams, Json.DataReplyBoolean, cancellationToken);

    public Task<Result<OpenResult>> OpenAsync(ConnectionProfile profile, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.Open, new OpenParams(profile), Json.OpenParams, Json.DataReplyOpenResult, cancellationToken);

    public Task<Result<bool>> CloseAsync(string connectionId, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.Close, new ConnectionParams(connectionId), Json.ConnectionParams, Json.DataReplyBoolean, cancellationToken);

    public Task<Result<IReadOnlyList<string>>> SchemasAsync(string connectionId, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.Schemas, new ConnectionParams(connectionId), Json.ConnectionParams, Json.DataReplyIReadOnlyListString, cancellationToken);

    public Task<Result<IReadOnlyList<SchemaObject>>> ObjectsAsync(string connectionId, string schema, ObjectKind? kind, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.Objects, new ObjectsParams(connectionId, schema, kind), Json.ObjectsParams, Json.DataReplyIReadOnlyListSchemaObject, cancellationToken);

    public Task<Result<TableDetails>> TableAsync(string connectionId, string schema, string name, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.Table, new ObjectParams(connectionId, schema, name, ObjectKind.Table), Json.ObjectParams, Json.DataReplyTableDetails, cancellationToken);

    public Task<Result<string>> DdlAsync(string connectionId, SchemaObject target, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.Ddl, new ObjectParams(connectionId, target.Schema, target.Name, target.Kind), Json.ObjectParams, Json.DataReplyString, cancellationToken);

    public Task<Result<IReadOnlyList<ObjectDependency>>> DependenciesAsync(string connectionId, SchemaObject target, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.Dependencies, new ObjectParams(connectionId, target.Schema, target.Name, target.Kind), Json.ObjectParams, Json.DataReplyIReadOnlyListObjectDependency, cancellationToken);

    public Task<Result<IReadOnlyList<SchemaObject>>> SearchAsync(string connectionId, string text, string? schema, int limit, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.Search, new SearchParams(connectionId, text, schema, limit), Json.SearchParams, Json.DataReplyIReadOnlyListSchemaObject, cancellationToken);

    public Task<Result<TablePage>> TablePageAsync(string connectionId, TableQuery query, int offset, int pageSize, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.TablePage, new TablePageParams(connectionId, query, offset, pageSize), Json.TablePageParams, Json.DataReplyTablePage, cancellationToken);

    public Task<Result<long>> TableCountAsync(string connectionId, TableQuery query, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.TableCount, new TableCountParams(connectionId, query), Json.TableCountParams, Json.DataReplyInt64, cancellationToken);

    public Task<Result<ExecutionResult>> ExecuteAsync(string connectionId, string sql, int pageSize, bool confirmed, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.Execute, new ExecuteParams(connectionId, sql, pageSize, confirmed), Json.ExecuteParams, Json.DataReplyExecutionResult, cancellationToken);

    public Task<Result<ResultPage>> FetchAsync(string connectionId, string resultId, int pageSize, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.Fetch, new FetchParams(connectionId, resultId, pageSize), Json.FetchParams, Json.DataReplyResultPage, cancellationToken);

    public Task<Result<bool>> CommitAsync(string connectionId, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.Commit, new ConnectionParams(connectionId), Json.ConnectionParams, Json.DataReplyBoolean, cancellationToken);

    public Task<Result<bool>> RollbackAsync(string connectionId, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.Rollback, new ConnectionParams(connectionId), Json.ConnectionParams, Json.DataReplyBoolean, cancellationToken);

    public Task<Result<bool>> TransactionStatusAsync(string connectionId, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.TransactionStatus, new ConnectionParams(connectionId), Json.ConnectionParams, Json.DataReplyBoolean, cancellationToken);

    public Task<Result<ExecutionPlan>> ExplainAsync(string connectionId, string sql, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.Explain, new ExplainParams(connectionId, sql), Json.ExplainParams, Json.DataReplyExecutionPlan, cancellationToken);

    public Task<Result<TablePage>> InspectAsync(string connectionId, string sql, int maxRows, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.Inspect, new InspectParams(connectionId, sql, maxRows), Json.InspectParams, Json.DataReplyTablePage, cancellationToken);

    public Task<Result<string>> ReadValueAsync(string connectionId, string valuesId, int row, int column, CancellationToken cancellationToken) =>
        CallAsync(DataMethods.ReadValue, new ReadValueParams(connectionId, valuesId, row, column), Json.ReadValueParams, Json.DataReplyString, cancellationToken);

    private async Task<Result<TResult>> CallAsync<TParams, TResult>(
        string method,
        TParams parameters,
        JsonTypeInfo<TParams> paramsType,
        JsonTypeInfo<DataReply<TResult>> replyType,
        CancellationToken cancellationToken)
    {
        var connection = await EnsureStartedAsync(cancellationToken).ConfigureAwait(false);
        if (connection.IsFailure)
            return connection.Error;

        var reply = await connection.Value.SendRequestAsync(method, parameters, paramsType, replyType, cancellationToken).ConfigureAwait(false);
        if (reply.IsFailure)
            return reply.Error;

        return reply.Value switch
        {
            { Error: { } error } => error.ToError(),
            { Value: { } value } => value,
            _ => Error.Protocol($"Resposta vazia do servidor de dados para {method}.", DataCodes.InvalidRequest),
        };
    }

    private async Task<Result<JsonRpcConnection>> EnsureStartedAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_connection is not null && _process is { HasExited: false } && !_connection.Completion.IsCompleted)
                return _connection;

            var restarting = _process is not null;
            await StopAsync().ConfigureAwait(false);

            var startInfo = DataServerLauncher.CreateStartInfo(options);
            if (startInfo.IsFailure)
                return startInfo.Error;

            Process process;
            try
            {
                process = Process.Start(startInfo.Value) ?? throw new InvalidOperationException("Process.Start retornou nulo.");
            }
            catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                return Error.Unavailable($"Não foi possível iniciar o servidor de dados: {exception.Message}", DataCodes.ServerStartFailed);
            }

            var connection = JsonRpcConnection.FromStreams(process.StandardOutput.BaseStream, process.StandardInput.BaseStream, _logger, framing: MessageFraming.Lines);
            connection.Start();
            _ = PumpStandardErrorAsync(process);
            (_process, _connection) = (process, connection);

            var initialized = await connection.SendRequestAsync(DataMethods.Initialize, new ConnectionParams(string.Empty), Json.ConnectionParams, Json.DataReplyInitializeResult, cancellationToken).ConfigureAwait(false);
            if (initialized.IsFailure || initialized.Value?.Value is not { } result)
            {
                await StopAsync().ConfigureAwait(false);
                return Error.Unavailable("O servidor de dados não respondeu ao iniciar.", DataCodes.ServerStartFailed);
            }

            Engines = result.Engines;
            ServerStarted(_logger, result.Version, process.Id);
            if (restarting)
                Restarted?.Invoke();

            return connection;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task PumpStandardErrorAsync(Process process)
    {
        try
        {
            while (await process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
                ServerStandardError(_logger, line);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
        }
    }

    private async Task StopAsync()
    {
        if (_connection is { } connection)
            await connection.DisposeAsync().ConfigureAwait(false);

        if (_process is { } process)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            process.Dispose();
        }

        (_process, _connection) = (null, null);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }

    /// <summary>
    /// Para quem só sabe descartar sem esperar (o contêiner de DI ao sair): mata o processo, se ainda
    /// estiver vivo. O caminho normal é <see cref="DisposeAsync"/>, que fecha a conexão antes.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;

        try
        {
            if (_process is { HasExited: false } process)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }

        _process?.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Servidor de dados {Version} iniciado (pid {ProcessId})")]
    private static partial void ServerStarted(ILogger logger, string version, int processId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Servidor de dados: {Line}")]
    private static partial void ServerStandardError(ILogger logger, string line);
}