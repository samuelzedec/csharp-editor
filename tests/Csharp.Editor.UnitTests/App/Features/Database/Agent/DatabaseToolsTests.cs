using System.Text.Json;

using Csharp.Editor.App.Features.Database;
using Csharp.Editor.App.Features.Database.Agent;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;
using Csharp.Editor.Protocol.Data;
using Csharp.Editor.UnitTests.Fakers.Core;

using NSubstitute;

namespace Csharp.Editor.UnitTests.App.Features.Database.Agent;

public sealed class DatabaseToolsTests
{
    private readonly IDataClient _client = Substitute.For<IDataClient>();
    private readonly IConnectionStore _store = Substitute.For<IConnectionStore>();
    private readonly IUiDispatcher _ui = Substitute.For<IUiDispatcher>();
    private readonly ConnectionProfile _structure = ConnectionProfileFaker.Of(DatabaseKind.PostgreSql).Generate();
    private readonly ConnectionProfile _data = ConnectionProfileFaker.Of(DatabaseKind.PostgreSql).Generate() with { Claude = ClaudeAccess.StructureAndData };
    private readonly ConnectionProfile _hidden = ConnectionProfileFaker.Of(DatabaseKind.Oracle).Generate() with { Claude = ClaudeAccess.None };
    private readonly OpenResult _opened = OpenResultFaker.Of("loja").Generate();

    public DatabaseToolsTests()
    {
        _store.LoadAsync(Arg.Any<CancellationToken>()).Returns(new ConnectionList(ConnectionList.CurrentVersion, [_structure, _data, _hidden]));
        _client.OpenAsync(Arg.Any<ConnectionProfile>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<OpenResult>>(_opened));
        _client.SchemasAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<IReadOnlyList<string>>>(new List<string>()));
        _ui.When(ui => ui.Post(Arg.Any<Action>())).Do(call => call.Arg<Action>()());
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static JsonElement Arguments(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private async Task<AgentDatabases> DatabasesAsync(params ConnectionProfile[] connected)
    {
        var database = new DatabaseViewModel(_client, _store, Substitute.For<IDatabaseDialogs>());
        await database.LoadAsync(Token);
        foreach (var node in database.Nodes.Where(node => connected.Contains(node.Profile)).ToList())
            await database.ConnectAsync(node, Token);

        return new AgentDatabases(database, _ui);
    }

    [Fact(DisplayName = "Deve listar só as conexões que o Claude pode ver, sem endereço nem usuário")]
    [Trait("Category", "Success")]
    public async Task Connections_MixedAccess_ShouldHideNoneAndSecrets()
    {
        // Arrange
        var tool = new ConnectionsTool(await DatabasesAsync(_data));

        // Act
        var result = await tool.CallAsync(Arguments("{}"), Token);

        // Assert
        result.Text.ShouldContain($"- {_structure.Name} (PostgreSQL): fechada, só estrutura");
        result.Text.ShouldContain($"- {_data.Name} (PostgreSQL): aberta, schema padrão loja, estrutura e dados");
        result.Text.ShouldNotContain(_hidden.Name);
        result.Text.ShouldNotContain(_data.Host);
        result.Text.ShouldNotContain(_data.Username);
    }

    [Fact(DisplayName = "Deve recusar consulta com dados numa conexão que deixa ver só a estrutura, sem ir ao servidor")]
    [Trait("Category", "Failed")]
    public async Task Query_StructureOnly_ShouldRefuseWithoutCallingServer()
    {
        // Arrange
        var tool = new QueryTool(await DatabasesAsync(_structure));

        // Act
        var result = await tool.CallAsync(Arguments($$"""{"connection":"{{_structure.Name}}","sql":"select 1"}"""), Token);

        // Assert
        result.IsError.ShouldBeTrue();
        result.Text.ShouldContain("só a estrutura");
        await _client.DidNotReceiveWithAnyArgs().InspectAsync(default!, default!, default, Token);
    }

    [Fact(DisplayName = "Deve recusar a conexão que o Claude não pode ver como se não existisse")]
    [Trait("Category", "Failed")]
    public async Task Describe_HiddenConnection_ShouldNotFind()
    {
        // Arrange
        var tool = new DescribeTableTool(await DatabasesAsync(_hidden));

        // Act
        var result = await tool.CallAsync(Arguments($$"""{"connection":"{{_hidden.Name}}","table":"cliente"}"""), Token);

        // Assert
        result.IsError.ShouldBeTrue();
        result.Text.ShouldContain($"Não há conexão \"{_hidden.Name}\"");
        await _client.DidNotReceiveWithAnyArgs().TableAsync(default!, default!, default!, Token);
    }

    [Fact(DisplayName = "Deve pedir para conectar quando a conexão está fechada")]
    [Trait("Category", "Failed")]
    public async Task Find_ClosedConnection_ShouldAskToConnect()
    {
        // Arrange
        var tool = new FindObjectsTool(await DatabasesAsync());

        // Act
        var result = await tool.CallAsync(Arguments($$"""{"connection":"{{_structure.Name}}","text":"cli"}"""), Token);

        // Assert
        result.IsError.ShouldBeTrue();
        result.Text.ShouldContain("está fechada");
    }

    [Fact(DisplayName = "Deve devolver as linhas com NULL explícito, sem quebra de linha e com valor cortado")]
    [Trait("Category", "Success")]
    public async Task Query_Rows_ShouldFormatValues()
    {
        // Arrange
        var page = new TablePage(
            [new ResultColumn("id", "int4", ColumnType.Number), new ResultColumn("nota", "text", ColumnType.Text)],
            new ResultPage([["1", "linha um\nlinha dois"], ["2", null], ["3", new string('x', 300)]], [new CellTruncation(0, 1, 9000)], HasMore: true, HitSizeLimit: false));
        _client.InspectAsync(_opened.ConnectionId, "select id, nota from cliente", 10, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<TablePage>>(page));
        var tool = new QueryTool(await DatabasesAsync(_data));

        // Act
        var result = await tool.CallAsync(Arguments($$"""{"connection":"{{_data.Name}}","sql":"select id, nota from cliente","maxRows":10}"""), Token);

        // Assert
        result.Text.Split('\n').ShouldBe(
        [
            "3 linhas (há mais; só estas foram lidas):",
            "id\tnota",
            "1\tlinha um linha dois…",
            "2\tNULL",
            $"3\t{new string('x', QueryTool.MaxValueChars)}…",
        ]);
    }

    [Fact(DisplayName = "Deve tentar o nome como o banco guarda quando o nome digitado não existe")]
    [Trait("Category", "Success")]
    public async Task Describe_TypedCase_ShouldRetryStoredName()
    {
        // Arrange
        var details = new TableDetails(
            new SchemaObject("loja", "cliente", ObjectKind.Table),
            "Clientes da loja",
            2350,
            [new TableColumn(1, "id", "integer", false, null, null, true), new TableColumn(2, "cidade_id", "integer", true, null, "Onde mora", false)],
            [new TableIndex("cliente_cidade_idx", ["cidade_id"], false)],
            [new ForeignKey("cliente_cidade_fk", "loja", "cliente", ["cidade_id"], "loja", "cidade", ["id"], null)],
            [new ForeignKey("pedido_cliente_fk", "loja", "pedido", ["cliente_id"], "loja", "cliente", ["id"], "CASCADE")]);
        _client.TableAsync(_opened.ConnectionId, "Loja", "Cliente", Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<TableDetails>>(Error.NotFound("Tabela não encontrada.")));
        _client.TableAsync(_opened.ConnectionId, "loja", "cliente", Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<TableDetails>>(details));
        var tool = new DescribeTableTool(await DatabasesAsync(_structure));

        // Act
        var result = await tool.CallAsync(Arguments($$"""{"connection":"{{_structure.Name}}","table":"Loja.Cliente"}"""), Token);

        // Assert
        result.IsError.ShouldBeFalse();
        result.Text.Split('\n').ShouldBe(
        [
            "tabela loja.cliente, cerca de 2350 linhas",
            "Comentário: Clientes da loja",
            "Colunas:",
            "- id integer NOT NULL (chave primária)",
            "- cidade_id integer: Onde mora",
            "Índices:",
            "- cliente_cidade_idx (cidade_id)",
            "Chaves estrangeiras:",
            "- (cidade_id) → loja.cidade (id)",
            "Referenciada por:",
            "- loja.pedido (cliente_id)",
        ]);
    }

    [Fact(DisplayName = "Deve descrever o plano em árvore com os pontos de atenção")]
    [Trait("Category", "Success")]
    public async Task Explain_Plan_ShouldDescribeTree()
    {
        // Arrange
        var scan = new PlanNode(2, "Seq Scan", "loja.cliente", 40.5, 2350, "Filter: (nome ~~ '%a%')", []);
        var plan = new ExecutionPlan(new PlanNode(1, "Aggregate", null, 46.38, 1, null, [scan]), [new PlanWarning(2, "Leitura completa de tabela grande.")]);
        _client.ExplainAsync(_opened.ConnectionId, "select count(*) from cliente", Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<ExecutionPlan>>(plan));
        var tool = new ExplainTool(await DatabasesAsync(_structure));

        // Act
        var result = await tool.CallAsync(Arguments($$"""{"connection":"{{_structure.Name}}","sql":"select count(*) from cliente"}"""), Token);

        // Assert
        result.Text.Split('\n').ShouldBe(
        [
            "Plano (estimado, a instrução não foi executada):",
            "1. Aggregate, custo 46.38, linhas 1",
            "  2. Seq Scan loja.cliente, custo 40.5, linhas 2350 [Filter: (nome ~~ '%a%')]",
            "Pontos de atenção:",
            "- passo 2: Leitura completa de tabela grande.",
        ]);
    }

    [Fact(DisplayName = "Deve liberar o cartão do db_query só para conexão aberta com dados")]
    [Trait("Category", "Success")]
    public async Task QueryCheck_Connections_ShouldFollowAccess()
    {
        // Arrange
        var databases = await DatabasesAsync(_structure, _data);

        // Act
        var checks = (databases.QueryCheck(_data.Name.ToUpperInvariant()), databases.QueryCheck(_structure.Name));

        // Assert
        checks.Item1.ShouldBe(new Csharp.Editor.App.Features.Claude.DatabaseQueryCheck(_data.Name, null));
        checks.Item2.Refusal.ShouldNotBeNull();
    }
}