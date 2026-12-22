using System.Data;
using System.Data.Common;

using Oracle.ManagedDataAccess.Client;

namespace Csharp.Editor.Data.Engines;

/// <summary>Atalhos para rodar SQL do servidor: bind por nome e cancelamento pelo driver.</summary>
internal static class Db
{
    public static DbCommand Command(DbConnection connection, string sql, IReadOnlyList<SqlParameter>? parameters = null, DbTransaction? transaction = null)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        if (command is OracleCommand oracle)
        {
            // Bind por nome: as consultas repetem o mesmo parâmetro. LONG inteiro: DATA_DEFAULT e afins são LONG.
            oracle.BindByName = true;
            oracle.InitialLONGFetchSize = -1;
        }

        foreach (var parameter in parameters ?? [])
        {
            var item = command.CreateParameter();
            item.ParameterName = parameter.Name;
            item.Value = parameter.Value;
            command.Parameters.Add(item);
        }

        return command;
    }

    /// <summary>Cancela o comando no banco quando o token cancela; o driver sozinho nem sempre interrompe.</summary>
    public static CancellationTokenRegistration CancelOn(DbCommand command, CancellationToken cancellationToken) =>
        cancellationToken.Register(static state =>
        {
            try
            {
                ((DbCommand)state!).Cancel();
            }
            catch (Exception exception) when (exception is DbException or InvalidOperationException or ObjectDisposedException)
            {
            }
        }, command);

    public static async Task<List<T>> QueryAsync<T>(
        DbConnection connection,
        string sql,
        IReadOnlyList<SqlParameter> parameters,
        Func<DbDataReader, T> map,
        CancellationToken cancellationToken,
        DbTransaction? transaction = null)
    {
        await using var command = Command(connection, sql, parameters, transaction);
        await using var cancel = CancelOn(command, cancellationToken);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        List<T> rows = [];
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            rows.Add(map(reader));

        return rows;
    }

    public static async Task<object?> ScalarAsync(DbConnection connection, string sql, IReadOnlyList<SqlParameter> parameters, CancellationToken cancellationToken, DbTransaction? transaction = null)
    {
        await using var command = Command(connection, sql, parameters, transaction);
        await using var cancel = CancelOn(command, cancellationToken);
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is DBNull ? null : value;
    }

    public static async Task ExecuteAsync(DbConnection connection, string sql, CancellationToken cancellationToken, DbTransaction? transaction = null)
    {
        await using var command = Command(connection, sql, null, transaction);
        await using var cancel = CancelOn(command, cancellationToken);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public static string? Text(this DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : System.Convert.ToString(reader.GetValue(ordinal), System.Globalization.CultureInfo.InvariantCulture);

    public static long? Long(this DbDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : System.Convert.ToInt64(reader.GetValue(ordinal), System.Globalization.CultureInfo.InvariantCulture);

    public static bool IsOpen(this DbConnection connection) => connection.State is ConnectionState.Open or ConnectionState.Executing or ConnectionState.Fetching;
}