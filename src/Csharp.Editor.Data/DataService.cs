using System.Collections.Concurrent;
using System.Data.Common;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;
using Csharp.Editor.Data.Engines;
using Csharp.Editor.Data.Engines.Oracle;
using Csharp.Editor.Data.Engines.PostgreSql;
using Csharp.Editor.Data.Secrets;
using Csharp.Editor.Data.Sessions;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.Data;

/// <param name="Id">Identifica a conexão nas chamadas seguintes.</param>
internal sealed record OpenedConnection(string Id, ServerInfo Server, string CurrentSchema, EngineCapabilities Capabilities);

/// <summary>
/// As conexões abertas e as senhas desta execução. Senha lembrada vem do cofre do sistema; senha informada sem
/// lembrar fica só em memória até o servidor fechar (ADR-0021).
/// </summary>
internal sealed partial class DataService(IReadOnlyList<IDatabaseEngine> engines, ISecretStore secrets, ILogger<DataService> logger) : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, DataConnection> _connections = new();
    private readonly ConcurrentDictionary<string, string> _passwords = new();

    public static IReadOnlyList<IDatabaseEngine> DefaultEngines => [new OracleEngine(), new PostgreSqlEngine()];

    public IReadOnlyList<EngineCapabilities> Engines => [.. engines.Select(engine => engine.Capabilities)];

    public async Task<Result<ServerInfo>> TestAsync(ConnectionProfile profile, string? password, CancellationToken cancellationToken)
    {
        if (Engine(profile.Kind) is not { } engine)
            return Unsupported(profile.Kind);

        password ??= Password(profile.Id);
        if (password is null)
            return NeedsPassword(profile);

        try
        {
            await using var connection = engine.CreateConnection(profile, password);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return await engine.ServerInfoAsync(connection, cancellationToken).ConfigureAwait(false);
        }
        catch (DbException exception)
        {
            return ConnectError(engine, profile, exception);
        }
        catch (ArgumentException exception)
        {
            return Error.Validation($"Opções de conexão inválidas: {exception.Message}", DataCodes.InvalidRequest);
        }
    }

    /// <summary>Guarda a senha para esta execução e, se pedido, no cofre. Devolve se ficou lembrada.</summary>
    public Result<bool> Unlock(string profileId, string password, bool remember)
    {
        _passwords[profileId] = password;
        if (!remember)
        {
            var deleted = secrets.Delete(profileId);
            if (deleted.IsFailure)
                SecretStoreFailed(logger, deleted.Error.Message);
            return false;
        }

        var written = secrets.Write(profileId, password);
        if (written.IsFailure)
        {
            SecretStoreFailed(logger, written.Error.Message);
            return false;
        }

        return true;
    }

    public Result<bool> Forget(string profileId)
    {
        _passwords.TryRemove(profileId, out _);
        var deleted = secrets.Delete(profileId);
        return deleted.IsFailure ? deleted.Error : true;
    }

    public async Task<Result<OpenedConnection>> OpenAsync(ConnectionProfile profile, CancellationToken cancellationToken)
    {
        if (Engine(profile.Kind) is not { } engine)
            return Unsupported(profile.Kind);

        if (Password(profile.Id) is not { } password)
            return NeedsPassword(profile);

        var connection = new DataConnection(Guid.NewGuid().ToString("n"), profile, engine, password);
        try
        {
            var (server, schema) = await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            _connections[connection.Id] = connection;
            ConnectionOpened(logger, profile.Name, profile.Kind, server.Version);
            return new OpenedConnection(connection.Id, server, schema, engine.Capabilities);
        }
        catch (DbException exception)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            return ConnectError(engine, profile, exception);
        }
        catch (ArgumentException exception)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            return Error.Validation($"Opções de conexão inválidas: {exception.Message}", DataCodes.InvalidRequest);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public async Task<Result<bool>> CloseAsync(string connectionId)
    {
        if (!_connections.TryRemove(connectionId, out var connection))
            return false;

        await connection.DisposeAsync().ConfigureAwait(false);
        return true;
    }

    /// <summary>Roda na conexão aberta; erro do banco vira <see cref="Result"/> com a mensagem do banco.</summary>
    public async Task<Result<T>> WithAsync<T>(string connectionId, Func<DataConnection, Task<Result<T>>> work)
    {
        if (!_connections.TryGetValue(connectionId, out var connection))
            return Error.NotFound("A conexão não está aberta. Conecte de novo.", DataCodes.UnknownConnection);

        try
        {
            return await work(connection).ConfigureAwait(false);
        }
        catch (DbException exception)
        {
            return connection.Engine.Translate(exception, DataCodes.QueryFailed);
        }
    }

    public Task<Result<T>> WithAsync<T>(string connectionId, Func<DataConnection, Task<T>> work) =>
        WithAsync(connectionId, async connection => Result<T>.Success(await work(connection).ConfigureAwait(false)));

    private IDatabaseEngine? Engine(DatabaseKind kind) => engines.FirstOrDefault(engine => engine.Kind == kind);

    private string? Password(string profileId)
    {
        if (_passwords.TryGetValue(profileId, out var password))
            return password;

        var stored = secrets.Read(profileId);
        if (stored.IsFailure)
        {
            SecretStoreFailed(logger, stored.Error.Message);
            return null;
        }

        return stored.Value;
    }

    private Error ConnectError(IDatabaseEngine engine, ConnectionProfile profile, DbException exception)
    {
        ConnectFailed(logger, profile.Name, profile.Kind, exception.Message);
        if (!engine.IsAuthenticationFailure(exception))
            return Error.Unavailable($"Não foi possível conectar em {profile.Name}: {exception.Message}", DataCodes.ConnectFailed);

        _passwords.TryRemove(profile.Id, out _);
        return Error.Validation($"Usuário ou senha recusados em {profile.Name}: {exception.Message}", DataCodes.NeedsPassword);
    }

    private static Error NeedsPassword(ConnectionProfile profile) =>
        Error.Validation($"Informe a senha de {profile.Username} em {profile.Name}.", DataCodes.NeedsPassword);

    private static Error Unsupported(DatabaseKind kind) =>
        Error.Validation($"O servidor de dados não sabe abrir {kind}.", DataCodes.NotSupported);

    public async ValueTask DisposeAsync()
    {
        foreach (var id in _connections.Keys)
            await CloseAsync(id).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Conexão {Name} aberta ({Kind} {Version})")]
    private static partial void ConnectionOpened(ILogger logger, string name, DatabaseKind kind, string version);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falha ao conectar em {Name} ({Kind}): {Reason}")]
    private static partial void ConnectFailed(ILogger logger, string name, DatabaseKind kind, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cofre de senhas: {Reason}")]
    private static partial void SecretStoreFailed(ILogger logger, string reason);
}