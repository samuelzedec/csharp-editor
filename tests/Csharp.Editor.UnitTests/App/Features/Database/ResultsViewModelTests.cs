using Csharp.Editor.App.Features.Database;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;
using Csharp.Editor.Protocol.Data;
using Csharp.Editor.UnitTests.Fakers.Core;

using NSubstitute;

namespace Csharp.Editor.UnitTests.App.Features.Database;

public sealed class ResultsViewModelTests
{
    private readonly IDataClient _client = Substitute.For<IDataClient>();
    private readonly IDatabaseDialogs _dialogs = Substitute.For<IDatabaseDialogs>();
    private readonly OpenConnection _connection = new(ConnectionProfileFaker.Of(DatabaseKind.PostgreSql).Generate(), "c1", OpenResultFaker.PostgreSql, "loja");
    private readonly ResultsViewModel _results;

    public ResultsViewModelTests() => _results = new ResultsViewModel(_client, _dialogs);

    private static ExecutionResult Query(int rows, bool hasMore = false, IReadOnlyList<CellTruncation>? truncated = null)
    {
        var page = TablePageFaker.Customers(rows, hasMore, truncated);
        return new ExecutionResult(hasMore ? "r1" : null, page.Columns, page.Page, null, [], 12, HasPendingTransaction: false);
    }

    private static ExecutionResult Write(long affected, bool pending = true) =>
        new(null, [], null, affected, [], 3, pending);

    private void Returns(string sql, params Result<ExecutionResult>[] results) =>
        _client.ExecuteAsync("c1", sql, ResultsViewModel.PageSize, Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(results[0], results.Skip(1).ToArray());

    private Task RunAsync(params string[] statements) => _results.RunAsync(_connection, statements, TestContext.Current.CancellationToken);

    [Fact(DisplayName = "Deve mostrar a grade e o resumo de uma consulta")]
    [Trait("Category", "Success")]
    public async Task RunAsync_Query_ShouldShowGridAndSummary()
    {
        // Arrange
        Returns("select * from cliente", Query(3));

        // Act
        await RunAsync("select * from cliente");

        // Assert
        var entry = _results.Selected.ShouldNotBeNull();
        entry.Grid!.Rows.Count.ShouldBe(3);
        entry.Summary.ShouldBe("3 linhas em 12 ms");
        entry.HasGrid.ShouldBeTrue();
        _results.IsRunning.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve mostrar as linhas alteradas e marcar a transação aberta na conexão")]
    [Trait("Category", "Success")]
    public async Task RunAsync_Write_ShouldMarkPendingTransaction()
    {
        // Arrange
        Returns("update cliente set ativo = false", Write(3));

        // Act
        await RunAsync("update cliente set ativo = false");

        // Assert
        _results.Selected!.Summary.ShouldBe("3 linhas alteradas em 3 ms");
        _results.HasPendingTransaction.ShouldBeTrue();
        _results.TransactionText.ShouldBe($"Transação aberta em {_connection.Profile.Name}");
    }

    [Fact(DisplayName = "Deve parar o script na primeira instrução que falhar")]
    [Trait("Category", "Failed")]
    public async Task RunAsync_ScriptWithError_ShouldStopAtFailure()
    {
        // Arrange
        Returns("select 1", Query(1));
        Returns("select x", Error.Failure("coluna x não existe", DataCodes.QueryFailed));
        _client.TransactionStatusAsync("c1", Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<bool>>(false));

        // Act
        await RunAsync("select 1", "select x", "select 2");

        // Assert
        _results.Entries.Count.ShouldBe(2);
        _results.Selected!.Error.ShouldBe("coluna x não existe");
        await _client.DidNotReceive().ExecuteAsync("c1", "select 2", Arg.Any<int>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Deve pedir confirmação na conexão que exige e executar de novo confirmado")]
    [Trait("Category", "Success")]
    public async Task RunAsync_ConfirmWrite_ShouldAskAndRetryConfirmed()
    {
        // Arrange
        _client.ExecuteAsync("c1", "delete from pedido", ResultsViewModel.PageSize, false, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Result<ExecutionResult>>(Error.Validation("confirme", DataCodes.ConfirmWrite)));
        _client.ExecuteAsync("c1", "delete from pedido", ResultsViewModel.PageSize, true, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Result<ExecutionResult>>(Write(9000)));
        _dialogs.ConfirmWriteAsync(_connection.Profile.Name, "delete from pedido").Returns(true);

        // Act
        await RunAsync("delete from pedido");

        // Assert
        _results.Selected!.Summary.ShouldBe("9.000 linhas alteradas em 3 ms");
    }

    [Fact(DisplayName = "Não deve executar a escrita quando o usuário não confirma")]
    [Trait("Category", "Failed")]
    public async Task RunAsync_ConfirmWriteDeclined_ShouldNotExecute()
    {
        // Arrange
        Returns("delete from pedido", Error.Validation("confirme", DataCodes.ConfirmWrite));
        _dialogs.ConfirmWriteAsync(_connection.Profile.Name, "delete from pedido").Returns(false);

        // Act
        await RunAsync("delete from pedido");

        // Assert
        _results.Selected!.HasError.ShouldBeTrue();
        await _client.DidNotReceive().ExecuteAsync("c1", "delete from pedido", Arg.Any<int>(), true, Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Deve marcar como cancelada e reler o estado da transação ao cancelar")]
    [Trait("Category", "Failed")]
    public async Task Cancel_Running_ShouldMarkCancelled()
    {
        // Arrange
        var started = new TaskCompletionSource();
        _client.ExecuteAsync("c1", "select pg_sleep(60)", Arg.Any<int>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                started.SetResult();
                await Task.Delay(Timeout.Infinite, call.ArgAt<CancellationToken>(4));
                return Result<ExecutionResult>.Success(Query(1));
            });
        _client.TransactionStatusAsync("c1", Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<bool>>(false));
        var running = RunAsync("select pg_sleep(60)");
        await started.Task;

        // Act
        _results.Cancel();
        await running;

        // Assert
        _results.Selected!.Summary.ShouldBe("cancelada");
        await _client.Received(1).TransactionStatusAsync("c1", Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Deve limpar a transação aberta depois do commit")]
    [Trait("Category", "Success")]
    public async Task CommitAsync_Pending_ShouldClearTransaction()
    {
        // Arrange
        Returns("update cliente set ativo = false", Write(1));
        _client.CommitAsync("c1", Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<bool>>(true));
        await RunAsync("update cliente set ativo = false");

        // Act
        var committed = await _results.CommitAsync(null, TestContext.Current.CancellationToken);

        // Assert
        committed.ShouldBeTrue();
        _results.HasPendingTransaction.ShouldBeFalse();
        _results.TransactionText.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve desfazer quando o usuário escolhe desfazer antes de desconectar")]
    [Trait("Category", "Success")]
    public async Task ResolvePendingAsync_Rollback_ShouldRollbackAndAllow()
    {
        // Arrange
        Returns("update cliente set ativo = false", Write(1));
        _client.RollbackAsync("c1", Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<bool>>(true));
        _dialogs.AskPendingTransactionAsync(_connection.Profile.Name, "desconectar").Returns(TransactionChoice.Rollback);
        await RunAsync("update cliente set ativo = false");

        // Act
        var allowed = await _results.ResolvePendingAsync(_connection, "desconectar", TestContext.Current.CancellationToken);

        // Assert
        allowed.ShouldBeTrue();
        await _client.Received(1).RollbackAsync("c1", Arg.Any<CancellationToken>());
        _results.HasPendingTransaction.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve manter tudo quando o usuário cancela a pergunta da transação aberta")]
    [Trait("Category", "Failed")]
    public async Task ResolvePendingAsync_Cancel_ShouldKeepTransaction()
    {
        // Arrange
        Returns("update cliente set ativo = false", Write(1));
        _dialogs.AskPendingTransactionAsync(_connection.Profile.Name, "sair").Returns(TransactionChoice.Cancel);
        await RunAsync("update cliente set ativo = false");

        // Act
        var allowed = await _results.ResolveAllPendingAsync("sair", TestContext.Current.CancellationToken);

        // Assert
        allowed.ShouldBeFalse();
        _results.HasPendingTransaction.ShouldBeTrue();
    }

    [Fact(DisplayName = "Não deve perguntar nada quando não há transação aberta")]
    [Trait("Category", "Success")]
    public async Task ResolvePendingAsync_NothingPending_ShouldAllowWithoutAsking()
    {
        // Act
        var allowed = await _results.ResolvePendingAsync(_connection, "desconectar", TestContext.Current.CancellationToken);

        // Assert
        allowed.ShouldBeTrue();
        await _dialogs.DidNotReceiveWithAnyArgs().AskPendingTransactionAsync(default!, default!);
    }

    [Fact(DisplayName = "Deve juntar a próxima página ao resultado e parar quando não há mais")]
    [Trait("Category", "Success")]
    public async Task FetchMoreAsync_HasMore_ShouldAppendRows()
    {
        // Arrange
        Returns("select * from cliente", Query(3, hasMore: true));
        _client.FetchAsync("c1", "r1", ResultsViewModel.PageSize, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Result<ResultPage>>(TablePageFaker.Customers(2).Page));
        await RunAsync("select * from cliente");

        // Act
        await _results.FetchMoreAsync(TestContext.Current.CancellationToken);

        // Assert
        _results.Selected!.Grid!.Rows.Count.ShouldBe(5);
        _results.Selected.HasMore.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve ler o valor inteiro de uma célula cortada para copiar")]
    [Trait("Category", "Success")]
    public async Task CellValueAsync_Truncated_ShouldReadFullValue()
    {
        // Arrange
        var full = new string('x', 9000);
        Returns("select * from cliente", Query(3, truncated: [new CellTruncation(2, 1, full.Length)]));
        _client.ReadValueAsync("c1", Arg.Any<string>(), 2, 1, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<string>>(full));
        await RunAsync("select * from cliente");

        // Act
        var value = await _results.CellValueAsync(2, 1, TestContext.Current.CancellationToken);

        // Assert
        value.ShouldBe(full);
    }

    [Fact(DisplayName = "Deve esquecer a transação de uma conexão que fechou")]
    [Trait("Category", "Success")]
    public async Task Forget_ClosedConnection_ShouldDropPending()
    {
        // Arrange
        Returns("update cliente set ativo = false", Write(1));
        await RunAsync("update cliente set ativo = false");

        // Act
        _results.Forget(_connection);

        // Assert
        _results.TransactionText.ShouldBeNull();
        _results.Connection.ShouldBeNull();
    }
}