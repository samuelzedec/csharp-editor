using Csharp.Editor.Core.Data;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Protocol.Data;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.IntegrationTests.Data;

/// <summary>O servidor de dados como a IDE o usa: processo próprio, JSON-RPC por linha.</summary>
[Collection(PostgresCollection.Name)]
public sealed class DataServerProcessTests(PostgresFixture postgres)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static DataServerOptions Options => new(Path.Combine(Path.GetTempPath(), "cse-data-logs"), [AppContext.BaseDirectory]);

    [Fact(DisplayName = "Deve subir o servidor e anunciar os bancos que ele abre")]
    [Trait("Category", "Success")]
    public async Task Start_FirstCall_ShouldAnnounceEngines()
    {
        // Arrange
        await using var client = new DataServerClient(Options, NullLoggerFactory.Instance);

        // Act
        var closed = await client.CloseAsync(Guid.NewGuid().ToString("n"), Token).WaitAsync(Timeout, Token);

        // Assert
        closed.Value.ShouldBeFalse();
        client.Engines.Select(engine => engine.Kind).ShouldBe([DatabaseKind.Oracle, DatabaseKind.PostgreSql]);
    }

    [Fact(DisplayName = "Deve abrir a conexão e rodar uma consulta pelo protocolo")]
    [Trait("Category", "Success")]
    public async Task Execute_ThroughProcess_ShouldReturnRows()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var client = new DataServerClient(Options, NullLoggerFactory.Instance);
        await client.UnlockAsync(profile.Id, postgres.Password, remember: false, Token).WaitAsync(Timeout, Token);
        var opened = (await client.OpenAsync(profile, Token).WaitAsync(Timeout, Token)).Value!;

        // Act
        var result = await client.ExecuteAsync(opened.ConnectionId, "select id, name, created from customer where id = 7", 10, false, Token).WaitAsync(Timeout, Token);

        // Assert
        opened.CurrentSchema.ShouldBe(postgres.Schema);
        result.Value!.Page!.Rows.ShouldHaveSingleItem().ShouldBe(["7", "Cliente 7", "2026-01-08"]);
        result.Value.Columns[2].Type.ShouldBe(ColumnType.Date);
    }

    [Fact(DisplayName = "Deve devolver o erro do banco com código pelo protocolo")]
    [Trait("Category", "Failed")]
    public async Task Execute_InvalidSql_ShouldReturnDomainError()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var client = new DataServerClient(Options, NullLoggerFactory.Instance);
        await client.UnlockAsync(profile.Id, postgres.Password, remember: false, Token).WaitAsync(Timeout, Token);
        var opened = (await client.OpenAsync(profile, Token).WaitAsync(Timeout, Token)).Value!;

        // Act
        var result = await client.ExecuteAsync(opened.ConnectionId, "selec 1", 10, false, Token).WaitAsync(Timeout, Token);

        // Assert
        result.Error!.Code.ShouldBe(DataCodes.QueryFailed);
        result.Error.Message.ShouldStartWith("42601");
    }

    [Fact(DisplayName = "Deve cancelar pelo protocolo a consulta longa")]
    [Trait("Category", "Failed")]
    public async Task Execute_CancelledThroughProtocol_ShouldStop()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var client = new DataServerClient(Options, NullLoggerFactory.Instance);
        await client.UnlockAsync(profile.Id, postgres.Password, remember: false, Token).WaitAsync(Timeout, Token);
        var opened = (await client.OpenAsync(profile, Token).WaitAsync(Timeout, Token)).Value!;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        cancel.CancelAfter(TimeSpan.FromMilliseconds(500));

        // Act
        await Should.ThrowAsync<OperationCanceledException>(() => client.ExecuteAsync(opened.ConnectionId, "select pg_sleep(30)", 10, false, cancel.Token).WaitAsync(Timeout, Token));
        var next = await client.ExecuteAsync(opened.ConnectionId, "select 2", 10, false, Token).WaitAsync(Timeout, Token);

        // Assert
        next.Value!.Page!.Rows[0][0].ShouldBe("2");
    }
}