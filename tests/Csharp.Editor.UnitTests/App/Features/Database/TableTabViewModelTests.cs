using Csharp.Editor.App.Features.Database;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;
using Csharp.Editor.Protocol.Data;
using Csharp.Editor.UnitTests.Fakers.Core;

using NSubstitute;

namespace Csharp.Editor.UnitTests.App.Features.Database;

public sealed class TableTabViewModelTests
{
    private readonly IDataClient _client = Substitute.For<IDataClient>();
    private readonly OpenConnection _connection = new(ConnectionProfileFaker.Of(DatabaseKind.PostgreSql).Generate(), "c1", OpenResultFaker.PostgreSql, "loja");
    private readonly SchemaObject _table = new("loja", "cliente", ObjectKind.Table);

    private static readonly ForeignKey CityKey = new("fk_cidade", "loja", "cliente", ["cidade_id"], "geo", "cidade", ["id"], "NO ACTION");

    private static readonly TableDetails Details = new(
        new SchemaObject("loja", "cliente", ObjectKind.Table),
        "Clientes da loja",
        1200,
        [
            new TableColumn(1, "id", "integer", false, null, null, true),
            new TableColumn(2, "nome", "text", false, null, "nome completo", false),
            new TableColumn(3, "cidade_id", "integer", true, null, null, false),
        ],
        [new TableIndex("cliente_pkey", ["id"], true)],
        [CityKey],
        []);

    public TableTabViewModelTests()
    {
        _client.TableAsync("c1", "loja", "cliente", Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<TableDetails>>(Details));
        _client.TablePageAsync("c1", Arg.Any<TableQuery>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Result<TablePage>>(TablePageFaker.Customers(3)));
    }

    private async Task<TableTabViewModel> LoadedAsync(IReadOnlyList<ColumnFilter>? filters = null)
    {
        var tab = new TableTabViewModel(_client, _connection, _table, filters);
        await tab.LoadAsync();
        return tab;
    }

    [Fact(DisplayName = "Deve carregar a estrutura e a primeira página, com a chave estrangeira como link")]
    [Trait("Category", "Success")]
    public async Task LoadAsync_Table_ShouldShowFirstPageAndLinks()
    {
        // Act
        var tab = await LoadedAsync();

        // Assert
        tab.Grid.Rows.Count.ShouldBe(3);
        tab.Grid.Columns.Select(column => column.IsLink).ShouldBe([false, false, true]);
        tab.PageText.ShouldBe("Linhas 1 a 3");
        tab.RowCountText.ShouldBe("≈ 1.200 linhas");
        tab.ColumnsGrid.Rows[0].ShouldBe(["id", "integer", "não", null, "sim", null]);
        tab.Sections.Select(section => section.Title).ShouldBe(["Dados", "Colunas", "Índices", "Relações", "DDL"]);
    }

    [Fact(DisplayName = "Deve mostrar só o código, sem grade, para uma função")]
    [Trait("Category", "Success")]
    public async Task LoadAsync_Function_ShouldShowOnlySource()
    {
        // Arrange
        var function = new SchemaObject("loja", "total_pedidos", ObjectKind.Function);
        _client.DdlAsync("c1", function, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<string>>("CREATE FUNCTION total_pedidos() ..."));
        var tab = new TableTabViewModel(_client, _connection, function);

        // Act
        await tab.LoadAsync();

        // Assert
        tab.HasData.ShouldBeFalse();
        tab.Sections.ShouldHaveSingleItem().Title.ShouldBe("Código");
        tab.Ddl.ShouldBe("CREATE FUNCTION total_pedidos() ...");
        await _client.DidNotReceiveWithAnyArgs().TablePageAsync(default!, default!, default, default, TestContext.Current.CancellationToken);
    }

    [Fact(DisplayName = "Deve ordenar crescente, depois decrescente e depois tirar a ordem no mesmo cabeçalho")]
    [Trait("Category", "Success")]
    public async Task SortAsync_SameColumnThreeTimes_ShouldCycle()
    {
        // Arrange
        var tab = await LoadedAsync();

        // Act
        await tab.SortAsync(1);
        var ascending = tab.Sort;
        await tab.SortAsync(1);
        var descending = tab.Sort;
        await tab.SortAsync(1);

        // Assert
        ascending.ShouldBe(new ColumnSort("nome", false));
        descending.ShouldBe(new ColumnSort("nome", true));
        tab.Sort.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve aplicar o filtro do editor e voltar para a primeira página com ele")]
    [Trait("Category", "Success")]
    public async Task ApplyFilterAsync_TextContains_ShouldReloadWithFilter()
    {
        // Arrange
        var tab = await LoadedAsync();
        tab.StartFilter(1);
        tab.FilterValue = "ana";

        // Act
        var applied = await tab.ApplyFilterAsync();

        // Assert
        applied.ShouldBeTrue();
        tab.Filters.ShouldHaveSingleItem().Text.ShouldBe("nome contém ana");
        await _client.Received(1).TablePageAsync(
            "c1",
            Arg.Is<TableQuery>(query => query.Filters.Count == 1 && query.Filters[0].Column == "nome" && query.Filters[0].Operator == FilterOperator.Contains && query.Filters[0].IgnoreCase && query.Filters[0].Values.SequenceEqual(new[] { "ana" })),
            Arg.Is(0),
            Arg.Is(TableTabViewModel.PageSize),
            Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Deve recusar o filtro sem valor e dizer o que falta")]
    [Trait("Category", "Failed")]
    public async Task ApplyFilterAsync_EmptyValue_ShouldNotApply()
    {
        // Arrange
        var tab = await LoadedAsync();
        tab.StartFilter(0);

        // Act
        var applied = await tab.ApplyFilterAsync();

        // Assert
        applied.ShouldBeFalse();
        tab.Filters.ShouldBeEmpty();
        tab.Error.ShouldBe("Preencha o valor do filtro.");
    }

    [Fact(DisplayName = "Deve seguir a chave estrangeira filtrando a tabela referenciada pelo valor da linha")]
    [Trait("Category", "Success")]
    public async Task FollowAsync_ForeignKeyCell_ShouldOpenReferencedTableFiltered()
    {
        // Arrange
        var tab = await LoadedAsync();
        (SchemaObject Target, IReadOnlyList<ColumnFilter>? Filters)? followed = null;
        tab.Follow = (target, filters) =>
        {
            followed = (target, filters);
            return Task.CompletedTask;
        };
        var value = tab.CellText(1, 2);

        // Act
        var result = await tab.FollowAsync(1, 2);

        // Assert
        result.ShouldBeTrue();
        followed.ShouldNotBeNull().Target.ShouldBe(new SchemaObject("geo", "cidade", ObjectKind.Table));
        var filter = followed.Value.Filters.ShouldNotBeNull().ShouldHaveSingleItem();
        (filter.Column, filter.Operator, filter.IgnoreCase).ShouldBe(("id", FilterOperator.Equals, false));
        filter.Values.ShouldBe([value!]);
    }

    [Fact(DisplayName = "Deve ignorar o pedido de seguir numa coluna que não é chave estrangeira")]
    [Trait("Category", "Failed")]
    public async Task FollowAsync_PlainColumn_ShouldDoNothing()
    {
        // Arrange
        var tab = await LoadedAsync();
        var called = false;
        tab.Follow = (_, _) =>
        {
            called = true;
            return Task.CompletedTask;
        };

        // Act
        var result = await tab.FollowAsync(0, 1);

        // Assert
        result.ShouldBeFalse();
        called.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve buscar o valor inteiro de uma célula cortada para o painel de valor")]
    [Trait("Category", "Success")]
    public async Task SelectCellAsync_TruncatedCell_ShouldReadFullValue()
    {
        // Arrange
        var page = TablePageFaker.Customers(2, truncated: [new CellTruncation(0, 1, 9000)]);
        _client.TablePageAsync("c1", Arg.Any<TableQuery>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<TablePage>>(page));
        _client.ReadValueAsync("c1", page.Page.ValuesId!, 0, 1, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<string>>("valor inteiro"));
        var tab = await LoadedAsync();

        // Act
        await tab.SelectCellAsync(0, 1);

        // Assert
        tab.ValueTitle.ShouldBe("nome  text");
        tab.ValueText.ShouldBe("valor inteiro");
        tab.IsValueLoading.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve andar para a próxima página a partir das linhas recebidas")]
    [Trait("Category", "Success")]
    public async Task NextPageAsync_HasMore_ShouldLoadFromNextOffset()
    {
        // Arrange
        _client.TablePageAsync("c1", Arg.Any<TableQuery>(), Arg.Is(0), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<TablePage>>(TablePageFaker.Customers(3, hasMore: true)));
        var tab = await LoadedAsync();

        // Act
        await tab.NextPageAsync();

        // Assert
        tab.Offset.ShouldBe(3);
        tab.CanPrevious.ShouldBeTrue();
        tab.Grid.FirstRowNumber.ShouldBe(4);
    }

    [Fact(DisplayName = "Deve mostrar o erro do banco sem perder a aba quando a página falhar")]
    [Trait("Category", "Failed")]
    public async Task LoadPageAsync_QueryFailed_ShouldShowError()
    {
        // Arrange
        _client.TablePageAsync("c1", Arg.Any<TableQuery>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Result<TablePage>>(Error.Failure("42P01: relação não existe", DataCodes.QueryFailed)));

        // Act
        var tab = await LoadedAsync();

        // Assert
        tab.Error.ShouldBe("42P01: relação não existe");
        tab.IsLoading.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve contar as linhas com os filtros e mostrar com separador de milhar")]
    [Trait("Category", "Success")]
    public async Task CountAsync_Table_ShouldShowFormattedCount()
    {
        // Arrange
        _client.TableCountAsync("c1", Arg.Any<TableQuery>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<long>>(1234567L));
        var tab = await LoadedAsync();

        // Act
        await tab.CountAsync();

        // Assert
        tab.RowCountText.ShouldBe("1.234.567 linhas");
    }

    [Theory(DisplayName = "Deve oferecer os operadores que fazem sentido para o tipo da coluna")]
    [Trait("Category", "Success")]
    [InlineData(ColumnType.Text, FilterOperator.Contains, 9)]
    [InlineData(ColumnType.Number, FilterOperator.Equals, 10)]
    [InlineData(ColumnType.Date, FilterOperator.Equals, 6)]
    [InlineData(ColumnType.Binary, FilterOperator.IsNull, 2)]
    public void OperatorsFor_ColumnType_ShouldMatchType(ColumnType type, FilterOperator first, int count)
    {
        // Act
        var operators = TableTabViewModel.OperatorsFor(type);

        // Assert
        operators[0].Value.ShouldBe(first);
        operators.Count.ShouldBe(count);
    }

    [Fact(DisplayName = "Deve descrever o filtro entre dois valores em português")]
    [Trait("Category", "Success")]
    public void Describe_Between_ShouldReadNaturally()
    {
        // Act
        var text = TableTabViewModel.Describe(new ColumnFilter("criado_em", FilterOperator.Between, ["01/01/2026", "31/01/2026"]));

        // Assert
        text.ShouldBe("criado_em entre 01/01/2026 e 31/01/2026");
    }

    [Fact(DisplayName = "Deve identificar a aba pelo objeto e pelos filtros")]
    [Trait("Category", "Success")]
    public void Key_SameObjectDifferentFilters_ShouldDiffer()
    {
        // Act
        var plain = new TableTabViewModel(_client, _connection, _table);
        var filtered = new TableTabViewModel(_client, _connection, _table, [new ColumnFilter("id", FilterOperator.Equals, ["7"])]);

        // Assert
        filtered.Key.ShouldNotBe(plain.Key);
        filtered.Filters.ShouldHaveSingleItem().Text.ShouldBe("id igual a 7");
    }

    [Fact(DisplayName = "Deve voltar para a estimativa ao limpar os filtros, sem manter a contagem filtrada")]
    [Trait("Category", "Success")]
    public async Task BugFix_ClearFilters_ShouldDropFilteredCount()
    {
        // Arrange
        _client.TableCountAsync("c1", Arg.Any<TableQuery>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<long>>(146L));
        var tab = await LoadedAsync([new ColumnFilter("nome", FilterOperator.StartsWith, ["ana"], true)]);
        await tab.CountAsync();

        // Act
        await tab.ClearFiltersAsync();

        // Assert
        tab.RowCountText.ShouldBe("≈ 1.200 linhas");
    }

    [Fact(DisplayName = "Deve terminar a carga sem erro quando a aba é fechada no meio dela")]
    [Trait("Category", "Failed")]
    public async Task BugFix_ClosedWhileLoading_ShouldNotThrow()
    {
        // Arrange
        var answer = new TaskCompletionSource<Result<TableDetails>>();
        _client.TableAsync("c1", "loja", "cliente", Arg.Any<CancellationToken>()).Returns(call =>
        {
            call.Arg<CancellationToken>().Register(() => answer.TrySetCanceled());
            return answer.Task;
        });
        var tab = new TableTabViewModel(_client, _connection, _table);
        var loading = tab.LoadAsync();

        // Act
        tab.Closed();

        // Assert
        await Should.NotThrowAsync(loading);
        await _client.DidNotReceiveWithAnyArgs().TablePageAsync(default!, default!, default, default, TestContext.Current.CancellationToken);
    }

    [Fact(DisplayName = "Deve mostrar o carregamento desde a leitura da estrutura até chegarem as linhas")]
    [Trait("Category", "Success")]
    public async Task BugFix_Opening_ShouldShowLoadingUntilRowsArrive()
    {
        // Arrange
        var details = new TaskCompletionSource<Result<TableDetails>>();
        var page = new TaskCompletionSource<Result<TablePage>>();
        _client.TableAsync("c1", "loja", "cliente", Arg.Any<CancellationToken>()).Returns(details.Task);
        _client.TablePageAsync("c1", Arg.Any<TableQuery>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(page.Task);
        var tab = new TableTabViewModel(_client, _connection, _table);

        // Act
        var loading = tab.LoadAsync();
        var duringDetails = tab.Placeholder;
        details.SetResult(Details);
        await Task.Yield();
        var duringPageIsLoading = tab.IsLoading;
        page.SetResult(TablePageFaker.Customers(3));
        await loading;

        // Assert
        duringDetails.ShouldNotBeNull().IsLoading.ShouldBeTrue();
        duringDetails.Title.ShouldBe("Lendo a estrutura de cliente…");
        duringPageIsLoading.ShouldBeTrue();
        tab.Placeholder.ShouldBeNull();
        tab.IsLoading.ShouldBeFalse();
    }

    [Theory(DisplayName = "Deve dizer que não há linhas e oferecer limpar os filtros só quando houver filtro")]
    [Trait("Category", "Success")]
    [InlineData(false, "Nenhuma linha")]
    [InlineData(true, "Nenhuma linha com esses filtros")]
    public async Task Placeholder_NoRows_ShouldExplain(bool filtered, string title)
    {
        // Arrange
        _client.TablePageAsync("c1", Arg.Any<TableQuery>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Result<TablePage>>(TablePageFaker.Customers(0)));

        // Act
        var tab = await LoadedAsync(filtered ? [new ColumnFilter("nome", FilterOperator.Equals, ["x"])] : null);

        // Assert
        var placeholder = tab.Placeholder.ShouldNotBeNull();
        placeholder.Kind.ShouldBe(PlaceholderKind.Empty);
        placeholder.Title.ShouldBe(title);
        placeholder.CanClearFilters.ShouldBe(filtered);
    }

    [Fact(DisplayName = "Deve mostrar a falha ao abrir no centro, sem repetir na faixa, e carregar ao tentar de novo")]
    [Trait("Category", "Failed")]
    public async Task ReloadAsync_AfterOpenFailed_ShouldLoadEverything()
    {
        // Arrange
        _client.TableAsync("c1", "loja", "cliente", Arg.Any<CancellationToken>()).Returns(
            Task.FromResult<Result<TableDetails>>(Error.Failure("ORA-03113", DataCodes.QueryFailed)),
            Task.FromResult<Result<TableDetails>>(Details));
        _client.TablePageAsync("c1", Arg.Any<TableQuery>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(
            Task.FromResult<Result<TablePage>>(Error.Failure("ORA-03114", DataCodes.QueryFailed)),
            Task.FromResult<Result<TablePage>>(TablePageFaker.Customers(3)));
        var tab = await LoadedAsync();
        var failed = tab.Placeholder;
        var bannerWhenFailed = tab.ShowsError;
        tab.Section = tab.Sections[1];
        var structure = tab.Placeholder;

        // Act
        await tab.ReloadAsync();

        // Assert
        failed.ShouldNotBeNull().IsFailed.ShouldBeTrue();
        failed.Detail.ShouldBe("ORA-03114");
        bannerWhenFailed.ShouldBeFalse();
        structure.ShouldNotBeNull().Detail.ShouldBe("ORA-03113");
        tab.Placeholder.ShouldBeNull();
        tab.Grid.Rows.Count.ShouldBe(3);
    }

    [Fact(DisplayName = "Deve mostrar a falha do DDL como erro, e não como código, e buscar ao tentar de novo")]
    [Trait("Category", "Failed")]
    public async Task ReloadAsync_AfterDdlFailed_ShouldLoadDdl()
    {
        // Arrange
        _client.DdlAsync("c1", _table, Arg.Any<CancellationToken>()).Returns(
            Task.FromResult<Result<string>>(Error.Failure("ORA-31603", DataCodes.QueryFailed)),
            Task.FromResult<Result<string>>("CREATE TABLE cliente"));
        var tab = await LoadedAsync();
        tab.Section = tab.Sections[^1];
        var failed = tab.Placeholder;
        var codeWhenFailed = tab.ShowsDdl;

        // Act
        await tab.ReloadAsync();

        // Assert
        failed.ShouldNotBeNull().Detail.ShouldBe("ORA-31603");
        codeWhenFailed.ShouldBeFalse();
        tab.Ddl.ShouldBe("CREATE TABLE cliente");
        tab.ShowsDdl.ShouldBeTrue();
    }
}