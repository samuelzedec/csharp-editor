using System.Diagnostics;

using Csharp.Editor.Core.Data;
using Csharp.Editor.Data;
using Csharp.Editor.Data.Secrets;

using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

namespace Csharp.Editor.IntegrationTests.Fixtures;

/// <summary>
/// PostgreSQL de teste: a connection string de <c>CSHARP_EDITOR_PG_TESTS</c> ou um container próprio
/// (<c>postgres:17-alpine</c>), reaproveitado entre execuções. Sem Docker, os testes são pulados. Cada execução
/// cria um schema novo e o apaga no fim.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public const string EnvironmentVariable = "CSHARP_EDITOR_PG_TESTS";

    private const string Container = "csharp-editor-tests-pg";
    private const int ContainerPort = 55433;
    private const string ContainerPassword = "ide_test";

    private NpgsqlConnectionStringBuilder? _builder;

    public bool IsAvailable => _builder is not null;

    public string SkipReason { get; private set; } = "PostgreSQL de teste indisponível.";

    public string Schema { get; } = "cse_" + Guid.NewGuid().ToString("n")[..10];

    public string Password => _builder!.Password!;

    public ConnectionProfile Profile(AccessMode access = AccessMode.Free) =>
        new(Guid.NewGuid().ToString("n"), "Testes", DatabaseKind.PostgreSql, _builder!.Host!, _builder.Port, _builder.Database!, _builder.Username!)
        {
            Access = access,
            DefaultSchema = Schema,
        };

    /// <summary>Serviço com a senha já informada para <paramref name="profile"/>.</summary>
    internal DataService Service(ConnectionProfile profile)
    {
        var service = new DataService(DataService.DefaultEngines, new MemorySecretStore(), NullLogger<DataService>.Instance);
        service.Unlock(profile.Id, Password, remember: false);
        return service;
    }

    internal async Task<string> OpenAsync(DataService service, ConnectionProfile profile)
    {
        var opened = await service.OpenAsync(profile, TestContext.Current.CancellationToken);
        opened.IsSuccess.ShouldBeTrue(opened.IsFailure ? opened.Error.Message : null);
        return opened.Value!.Id;
    }

    public async ValueTask InitializeAsync()
    {
        var builder = Environment.GetEnvironmentVariable(EnvironmentVariable) is { Length: > 0 } configured
            ? new NpgsqlConnectionStringBuilder(configured)
            : await StartContainerAsync();
        if (builder is null)
            return;

        builder.Pooling = false;
        builder.Timeout = 5;
        if (!await WaitReadyAsync(builder))
        {
            SkipReason = $"O PostgreSQL de teste em {builder.Host}:{builder.Port} não respondeu.";
            return;
        }

        _builder = builder;
        await ExecuteAsync(Seed.Replace("{schema}", Schema, StringComparison.Ordinal));
    }

    public async ValueTask DisposeAsync()
    {
        if (_builder is not null)
            await ExecuteAsync($"DROP SCHEMA IF EXISTS {Schema} CASCADE");
    }

    public async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_builder!.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<object?> ScalarAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_builder!.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }

    private async Task<NpgsqlConnectionStringBuilder?> StartContainerAsync()
    {
        if (await DockerAsync("info", "--format", "{{.ServerVersion}}") is not (0, _))
        {
            SkipReason = $"Sem Docker e sem {EnvironmentVariable}: testes do PostgreSQL pulados.";
            return null;
        }

        var (status, state) = await DockerAsync("inspect", "--format", "{{.State.Status}}", Container);
        if (status != 0)
        {
            var (run, output) = await DockerAsync(
                "run", "-d", "--name", Container,
                "-e", "POSTGRES_USER=ide", "-e", $"POSTGRES_PASSWORD={ContainerPassword}", "-e", "POSTGRES_DB=ide",
                "-p", $"127.0.0.1:{ContainerPort}:5432", "postgres:17-alpine");
            if (run != 0)
            {
                SkipReason = $"Não foi possível subir o container do PostgreSQL: {output}";
                return null;
            }
        }
        else if (state.Trim() != "running")
        {
            await DockerAsync("start", Container);
        }

        return new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = ContainerPort,
            Username = "ide",
            Password = ContainerPassword,
            Database = "ide",
        };
    }

    private static async Task<bool> WaitReadyAsync(NpgsqlConnectionStringBuilder builder)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                await using var connection = new NpgsqlConnection(builder.ConnectionString);
                await connection.OpenAsync();
                return true;
            }
            catch (Exception exception) when (exception is NpgsqlException or TimeoutException)
            {
                await Task.Delay(500);
            }
        }

        return false;
    }

    private static async Task<(int ExitCode, string Output)> DockerAsync(params string[] arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo("docker") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var argument in arguments)
                startInfo.ArgumentList.Add(argument);

            using var process = Process.Start(startInfo)!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var output = await process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = await process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, output + error);
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            return (-1, exception.Message);
        }
    }

    private const string Seed = """
        CREATE SCHEMA {schema};
        CREATE TABLE {schema}.customer (
            id integer PRIMARY KEY,
            name varchar(80) NOT NULL,
            created date,
            active boolean DEFAULT true,
            notes text
        );
        COMMENT ON TABLE {schema}.customer IS 'Clientes';
        CREATE INDEX customer_name_ix ON {schema}.customer (name);
        CREATE TABLE {schema}.orders (
            id serial PRIMARY KEY,
            customer_id integer NOT NULL REFERENCES {schema}.customer (id) ON DELETE CASCADE,
            total numeric(10,2)
        );
        CREATE VIEW {schema}.active_customer AS SELECT id, name FROM {schema}.customer WHERE active;
        CREATE FUNCTION {schema}.double_it(x integer) RETURNS integer AS $$ SELECT x * 2 $$ LANGUAGE sql;
        INSERT INTO {schema}.customer (id, name, created, active)
             SELECT n, 'Cliente ' || n, DATE '2026-01-01' + n, n % 2 = 0 FROM generate_series(1, 1200) n;
        UPDATE {schema}.customer SET notes = repeat('x', 10000) WHERE id = 1;
        INSERT INTO {schema}.orders (customer_id, total) SELECT n, n * 1.5 FROM generate_series(1, 30) n;
        ANALYZE {schema}.customer;
        """;
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "PostgreSQL";
}