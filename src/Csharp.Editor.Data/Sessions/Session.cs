using System.Data.Common;

using Csharp.Editor.Core.Data;
using Csharp.Editor.Data.Engines;

namespace Csharp.Editor.Data.Sessions;

/// <summary>
/// Uma sessão do banco, usada por um pedido de cada vez. Reabre sozinha se a conexão cair; <see cref="Generation"/>
/// muda a cada abertura, para quem guarda estado da sessão (a transação do console) saber que ele se perdeu.
/// </summary>
internal sealed class Session(IDatabaseEngine engine, ConnectionProfile profile, string? password, bool withMessages) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DbConnection? _connection;

    public List<string>? Messages { get; } = withMessages ? [] : null;

    public int Generation { get; private set; }

    public async Task<T> RunAsync<T>(Func<DbConnection, Task<T>> work, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var connection = await EnsureOpenAsync(cancellationToken).ConfigureAwait(false);
            return await work(connection).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Roda só se a sessão já está aberta: fechar não deve abrir conexão.</summary>
    public async Task IfOpenAsync(Func<DbConnection, Task> work)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_connection is not null && _connection.IsOpen())
                await work(_connection).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<DbConnection> EnsureOpenAsync(CancellationToken cancellationToken)
    {
        if (_connection is not null && _connection.IsOpen())
            return _connection;

        if (_connection is not null)
            await _connection.DisposeAsync().ConfigureAwait(false);

        _connection = null;
        var connection = engine.CreateConnection(profile, password);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await engine.PrepareAsync(connection, profile, Messages, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        _connection = connection;
        Generation++;
        return connection;
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_connection is not null)
                await _connection.DisposeAsync().ConfigureAwait(false);
            _connection = null;
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }
}