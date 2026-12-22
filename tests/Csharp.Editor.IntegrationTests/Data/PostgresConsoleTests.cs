using Csharp.Editor.Core.Data;
using Csharp.Editor.IntegrationTests.Fixtures;

namespace Csharp.Editor.IntegrationTests.Data;

[Collection(PostgresCollection.Name)]
public sealed class PostgresConsoleTests(PostgresFixture postgres)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(DisplayName = "Deve paginar o resultado e fechar o cursor na última página")]
    [Trait("Category", "Success")]
    public async Task Execute_LargeResult_ShouldPageUntilTheEnd()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);

        // Act
        var first = (await service.WithAsync(id, connection => connection.ExecuteAsync("select id, name from customer order by id", 1000, false, Token))).Value!;
        var second = (await service.WithAsync(id, connection => connection.FetchAsync(first.ResultId!, 1000, Token))).Value!;
        var closed = await service.WithAsync(id, connection => connection.FetchAsync(first.ResultId!, 1000, Token));

        // Assert
        first.Columns.Select(column => (column.Name, column.Type)).ShouldBe([("id", ColumnType.Number), ("name", ColumnType.Text)]);
        first.Page!.Rows.Count.ShouldBe(1000);
        first.Page.HasMore.ShouldBeTrue();
        second.Rows.Count.ShouldBe(200);
        second.Rows[0].ShouldBe(["1001", "Cliente 1001"]);
        second.HasMore.ShouldBeFalse();
        closed.Error!.Code.ShouldBe(DataCodes.ResultClosed);
    }

    [Fact(DisplayName = "Deve cortar texto longo na grade e devolver o valor inteiro a pedido")]
    [Trait("Category", "Success")]
    public async Task Execute_LongText_ShouldTruncateAndKeepFullValue()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);

        // Act
        var result = (await service.WithAsync(id, connection => connection.ExecuteAsync("select notes from customer where id = 1", 100, false, Token))).Value!;
        var full = await service.WithAsync(id, connection => Task.FromResult(connection.ReadValue(result.Page!.ValuesId!, 0, 0)));

        // Assert
        result.Page!.Rows[0][0]!.Length.ShouldBe(4000);
        result.Page.Truncated.ShouldHaveSingleItem().FullLength.ShouldBe(10000);
        full.Value!.Length.ShouldBe(10000);
    }

    [Fact(DisplayName = "Deve deixar a escrita pendente até o rollback desfazer")]
    [Trait("Category", "Success")]
    public async Task Execute_UpdateThenRollback_ShouldRestoreValue()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);

        // Act
        var update = (await service.WithAsync(id, connection => connection.ExecuteAsync("update customer set name = 'Alterado' where id = 2", 100, false, Token))).Value!;
        var outside = await postgres.ScalarAsync($"select name from {postgres.Schema}.customer where id = 2");
        var pending = await service.WithAsync(id, connection => connection.HasPendingTransactionAsync(Token));
        await service.WithAsync(id, connection => connection.RollbackAsync(Token));
        var after = (await service.WithAsync(id, connection => connection.ExecuteAsync("select name from customer where id = 2", 10, false, Token))).Value!;

        // Assert
        update.RowsAffected.ShouldBe(1);
        update.HasPendingTransaction.ShouldBeTrue();
        outside.ShouldBe("Cliente 2");
        pending.Value.ShouldBeTrue();
        after.Page!.Rows[0][0].ShouldBe("Cliente 2");
        after.HasPendingTransaction.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve manter a transação depois de uma instrução com erro")]
    [Trait("Category", "Success")]
    public async Task Execute_ErrorInsideTransaction_ShouldKeepEarlierWrites()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);
        await service.WithAsync(id, connection => connection.ExecuteAsync("update customer set name = 'Mantido' where id = 3", 10, false, Token));

        // Act
        var failed = await service.WithAsync(id, connection => connection.ExecuteAsync("select * from tabela_que_nao_existe", 10, false, Token));
        var read = (await service.WithAsync(id, connection => connection.ExecuteAsync("select name from customer where id = 3", 10, false, Token))).Value!;
        await service.WithAsync(id, connection => connection.RollbackAsync(Token));

        // Assert
        failed.Error!.Message.ShouldStartWith("42P01");
        read.Page!.Rows[0][0].ShouldBe("Mantido");
        read.HasPendingTransaction.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve recusar escrita numa conexão somente leitura")]
    [Trait("Category", "Failed")]
    public async Task Execute_WriteOnReadOnly_ShouldBeRefused()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile(AccessMode.ReadOnly);
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);

        // Act
        var refused = await service.WithAsync(id, connection => connection.ExecuteAsync("delete from orders", 10, true, Token));
        var sneaky = await service.WithAsync(id, connection => connection.ExecuteAsync("select nextval('orders_id_seq')", 10, false, Token));

        // Assert
        refused.Error!.Code.ShouldBe(DataCodes.WriteRefused);
        sneaky.Error!.Code.ShouldBe(DataCodes.WriteRefused);
    }

    [Fact(DisplayName = "Deve pedir confirmação antes de escrever e rodar depois de confirmada")]
    [Trait("Category", "Success")]
    public async Task Execute_ConfirmWrites_ShouldAskThenRun()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile(AccessMode.ConfirmWrites);
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);

        // Act
        var asked = await service.WithAsync(id, connection => connection.ExecuteAsync("update customer set active = false where id = 4", 10, false, Token));
        var confirmed = await service.WithAsync(id, connection => connection.ExecuteAsync("update customer set active = false where id = 4", 10, true, Token));
        await service.WithAsync(id, connection => connection.RollbackAsync(Token));

        // Assert
        asked.Error!.Code.ShouldBe(DataCodes.ConfirmWrite);
        confirmed.Value!.RowsAffected.ShouldBe(1);
    }

    [Fact(DisplayName = "Deve cancelar a consulta longa e seguir usando a conexão")]
    [Trait("Category", "Failed")]
    public async Task Execute_Cancelled_ShouldStopAndKeepSession()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        cancel.CancelAfter(TimeSpan.FromMilliseconds(400));
        var started = DateTime.UtcNow;

        // Act
        await Should.ThrowAsync<OperationCanceledException>(() => service.WithAsync(id, connection => connection.ExecuteAsync("select pg_sleep(30)", 10, false, cancel.Token)));
        var next = await service.WithAsync(id, connection => connection.ExecuteAsync("select 1", 10, false, Token));

        // Assert
        (DateTime.UtcNow - started).ShouldBeLessThan(TimeSpan.FromSeconds(10));
        next.Value!.Page!.Rows[0][0].ShouldBe("1");
    }

    [Fact(DisplayName = "Deve trazer as mensagens do servidor da instrução")]
    [Trait("Category", "Success")]
    public async Task Execute_RaiseNotice_ShouldReturnMessage()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile(AccessMode.ConfirmWrites);
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);

        // Act
        var result = await service.WithAsync(id, connection => connection.ExecuteAsync("do $$ begin raise notice 'olá do servidor'; end $$", 10, true, Token));
        await service.WithAsync(id, connection => connection.RollbackAsync(Token));

        // Assert
        result.Value!.Messages.ShouldContain("NOTICE: olá do servidor");
    }

    [Fact(DisplayName = "Deve recusar mais de uma instrução por chamada")]
    [Trait("Category", "Failed")]
    public async Task Execute_TwoStatements_ShouldBeRefused()
    {
        // Arrange
        Assert.SkipUnless(postgres.IsAvailable, postgres.SkipReason);
        var profile = postgres.Profile();
        await using var service = postgres.Service(profile);
        var id = await postgres.OpenAsync(service, profile);

        // Act
        var result = await service.WithAsync(id, connection => connection.ExecuteAsync("select 1; delete from orders", 10, false, Token));

        // Assert
        result.Error!.Code.ShouldBe(DataCodes.InvalidRequest);
    }
}