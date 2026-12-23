using Csharp.Editor.App.Features.Database;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;
using Csharp.Editor.Protocol.Data;
using Csharp.Editor.UnitTests.Fakers.Core;

using NSubstitute;

namespace Csharp.Editor.UnitTests.App.Features.Database;

public sealed class DatabaseViewModelTests : IDisposable
{
    private readonly IDataClient _client = Substitute.For<IDataClient>();
    private readonly IConnectionStore _store = Substitute.For<IConnectionStore>();
    private readonly IDatabaseDialogs _dialogs = Substitute.For<IDatabaseDialogs>();
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"database-{Guid.NewGuid():N}");
    private readonly ConnectionProfile _profile = ConnectionProfileFaker.Of(DatabaseKind.PostgreSql).Generate();

    public DatabaseViewModelTests()
    {
        _store.LoadAsync(Arg.Any<CancellationToken>()).Returns(new ConnectionList(ConnectionList.CurrentVersion, [_profile]));
        _client.SchemasAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<IReadOnlyList<string>>>(new List<string> { "public", "loja" }));
        _client.ObjectsAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<ObjectKind?>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<Result<IReadOnlyList<SchemaObject>>>(SchemaObjectFaker.Of(call.ArgAt<string>(1), call.ArgAt<ObjectKind?>(2) ?? ObjectKind.Table).Generate(3)));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private async Task<DatabaseViewModel> LoadedAsync()
    {
        var viewModel = new DatabaseViewModel(_client, _store, _dialogs);
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);
        return viewModel;
    }

    private void OpensWith(params Result<OpenResult>[] results) =>
        _client.OpenAsync(_profile, Arg.Any<CancellationToken>()).Returns(
            Task.FromResult(results[0]),
            [.. results.Skip(1).Select(Task.FromResult)]);

    private static Result<OpenResult> NeedsPassword(string message = "Informe a senha") => Error.Unavailable(message, DataCodes.NeedsPassword);

    [Fact(DisplayName = "Deve mostrar as conexões salvas fechadas, com banco e endereço")]
    [Trait("Category", "Success")]
    public async Task LoadAsync_SavedProfiles_ShouldListClosedConnections()
    {
        // Act
        var viewModel = await LoadedAsync();

        // Assert
        var node = viewModel.Nodes.ShouldHaveSingleItem();
        node.Name.ShouldBe(_profile.Name);
        node.Detail.ShouldBe($"PostgreSQL, {_profile.Host}/{_profile.Database}");
        node.IsExpanded.ShouldBeFalse();
        viewModel.IsEmpty.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve abrir a conexão, listar os schemas e expandir o atual com os tipos do banco")]
    [Trait("Category", "Success")]
    public async Task ActivateAsync_Connection_ShouldOpenAndExpandCurrentSchema()
    {
        // Arrange
        OpensWith(OpenResultFaker.Of("loja").Generate());
        var viewModel = await LoadedAsync();

        // Act
        await viewModel.ActivateAsync(viewModel.Nodes[0], TestContext.Current.CancellationToken);

        // Assert
        viewModel.Nodes.Select(node => node.Name).ShouldBe([_profile.Name, "loja", "Tabelas", "Views", "Funções", "public"]);
        viewModel.Nodes[0].IsConnected.ShouldBeTrue();
        viewModel.Nodes[1].IsBold.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve pedir a senha, mandar para o servidor e conectar quando ela faltar")]
    [Trait("Category", "Success")]
    public async Task ConnectAsync_PasswordMissing_ShouldAskUnlockAndOpen()
    {
        // Arrange
        var password = new Faker().Internet.Password();
        OpensWith(NeedsPassword(), OpenResultFaker.Of("public").Generate());
        _dialogs.AskPasswordAsync(_profile, null).Returns(new PasswordAnswer(password, Remember: true));
        _client.UnlockAsync(_profile.Id, password, true, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<bool>>(true));
        var viewModel = await LoadedAsync();

        // Act
        var connection = await viewModel.ConnectAsync(viewModel.Nodes[0], TestContext.Current.CancellationToken);

        // Assert
        connection.ShouldNotBeNull().Profile.ShouldBe(_profile);
        await _client.Received(1).UnlockAsync(_profile.Id, password, true, Arg.Any<CancellationToken>());
        viewModel.Toasts.Items.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve perguntar de novo dizendo o motivo quando a senha estiver errada")]
    [Trait("Category", "Failed")]
    public async Task ConnectAsync_WrongPassword_ShouldAskAgainWithProblem()
    {
        // Arrange
        OpensWith(NeedsPassword(), NeedsPassword("Senha incorreta"), OpenResultFaker.Of("public").Generate());
        _dialogs.AskPasswordAsync(_profile, Arg.Any<string?>()).Returns(new PasswordAnswer("x", Remember: false));
        _client.UnlockAsync(_profile.Id, "x", false, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<bool>>(true));
        var viewModel = await LoadedAsync();

        // Act
        await viewModel.ConnectAsync(viewModel.Nodes[0], TestContext.Current.CancellationToken);

        // Assert
        await _dialogs.Received(1).AskPasswordAsync(_profile, null);
        await _dialogs.Received(1).AskPasswordAsync(_profile, "Senha incorreta");
    }

    [Fact(DisplayName = "Deve voltar a conexão para fechada quando o usuário cancelar a senha")]
    [Trait("Category", "Failed")]
    public async Task ConnectAsync_PasswordCancelled_ShouldStayDisconnected()
    {
        // Arrange
        OpensWith(NeedsPassword());
        _dialogs.AskPasswordAsync(_profile, null).Returns((PasswordAnswer?)null);
        var viewModel = await LoadedAsync();

        // Act
        var connection = await viewModel.ConnectAsync(viewModel.Nodes[0], TestContext.Current.CancellationToken);

        // Assert
        connection.ShouldBeNull();
        viewModel.Nodes[0].State.ShouldBe(ConnectionState.Disconnected);
        await _client.DidNotReceiveWithAnyArgs().UnlockAsync(default!, default!, default, TestContext.Current.CancellationToken);
    }

    [Fact(DisplayName = "Deve avisar quando o cofre não guardar a senha pedida para lembrar")]
    [Trait("Category", "Failed")]
    public async Task ConnectAsync_VaultUnavailable_ShouldWarn()
    {
        // Arrange
        OpensWith(NeedsPassword(), OpenResultFaker.Of("public").Generate());
        _dialogs.AskPasswordAsync(_profile, null).Returns(new PasswordAnswer("x", Remember: true));
        _client.UnlockAsync(_profile.Id, "x", true, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<bool>>(false));
        var viewModel = await LoadedAsync();

        // Act
        await viewModel.ConnectAsync(viewModel.Nodes[0], TestContext.Current.CancellationToken);

        // Assert
        viewModel.Toasts.Items[^1].Message.ShouldBe("O cofre do sistema não guardou a senha; ela vale até fechar a IDE.");
    }

    [Fact(DisplayName = "Deve mostrar o erro e marcar a conexão como falha quando o banco recusar")]
    [Trait("Category", "Failed")]
    public async Task ConnectAsync_ConnectFailed_ShouldShowToast()
    {
        // Arrange
        OpensWith(Error.Unavailable("host não responde", DataCodes.ConnectFailed));
        var viewModel = await LoadedAsync();

        // Act
        await viewModel.ActivateAsync(viewModel.Nodes[0], TestContext.Current.CancellationToken);

        // Assert
        viewModel.Nodes[0].State.ShouldBe(ConnectionState.Failed);
        var toast = viewModel.Toasts.Items.ShouldHaveSingleItem();
        toast.IsError.ShouldBeTrue();
        toast.Title.ShouldBe($"{_profile.Name}: não foi possível conectar");
        toast.Message.ShouldBe("host não responde");
        viewModel.Nodes.ShouldHaveSingleItem();
    }

    [Fact(DisplayName = "Deve carregar os objetos do grupo ao abrir e mostrar a contagem")]
    [Trait("Category", "Success")]
    public async Task ToggleAsync_Group_ShouldLoadObjects()
    {
        // Arrange
        OpensWith(OpenResultFaker.Of("loja").Generate());
        var viewModel = await LoadedAsync();
        await viewModel.ActivateAsync(viewModel.Nodes[0], TestContext.Current.CancellationToken);
        var tables = viewModel.Nodes.First(node => node.Name == "Tabelas");

        // Act
        await viewModel.ToggleAsync(tables, TestContext.Current.CancellationToken);

        // Assert
        tables.Detail.ShouldBe("3");
        viewModel.Nodes.Count(node => node.Kind == DatabaseNodeKind.Object).ShouldBe(3);
        await _client.Received(1).ObjectsAsync(Arg.Any<string>(), "loja", ObjectKind.Table, Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Deve esconder os objetos carregados que não batem com o filtro")]
    [Trait("Category", "Success")]
    public async Task Filter_LoadedObjects_ShouldHideNonMatching()
    {
        // Arrange
        OpensWith(OpenResultFaker.Of("loja").Generate());
        var viewModel = await LoadedAsync();
        await viewModel.ActivateAsync(viewModel.Nodes[0], TestContext.Current.CancellationToken);
        await viewModel.ToggleAsync(viewModel.Nodes.First(node => node.Name == "Tabelas"), TestContext.Current.CancellationToken);
        var target = viewModel.Nodes.First(node => node.Kind == DatabaseNodeKind.Object);

        // Act
        viewModel.Filter = target.Name.ToUpperInvariant();

        // Assert
        viewModel.Nodes.Where(node => node.Kind == DatabaseNodeKind.Object).ShouldHaveSingleItem().ShouldBe(target);
    }

    [Fact(DisplayName = "Deve abrir o objeto pela conexão aberta quando ativado")]
    [Trait("Category", "Success")]
    public async Task ActivateAsync_Object_ShouldRequestTab()
    {
        // Arrange
        OpensWith(OpenResultFaker.Of("loja").Generate());
        var viewModel = await LoadedAsync();
        (OpenConnection Connection, SchemaObject Target)? opened = null;
        viewModel.OpenObject = (connection, target, _) =>
        {
            opened = (connection, target);
            return Task.CompletedTask;
        };
        await viewModel.ActivateAsync(viewModel.Nodes[0], TestContext.Current.CancellationToken);
        await viewModel.ToggleAsync(viewModel.Nodes.First(node => node.Name == "Tabelas"), TestContext.Current.CancellationToken);
        var node = viewModel.Nodes.First(item => item.Kind == DatabaseNodeKind.Object);

        // Act
        await viewModel.ActivateAsync(node, TestContext.Current.CancellationToken);

        // Assert
        opened.ShouldNotBeNull().Target.ShouldBe(node.Target);
        opened.Value.Connection.Profile.ShouldBe(_profile);
    }

    [Fact(DisplayName = "Deve fechar a conexão no servidor, recolher a árvore e avisar as abas")]
    [Trait("Category", "Success")]
    public async Task DisconnectAsync_OpenConnection_ShouldCloseAndCollapse()
    {
        // Arrange
        OpensWith(OpenResultFaker.Of("loja").Generate());
        _client.CloseAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<bool>>(true));
        var viewModel = await LoadedAsync();
        var connection = await viewModel.ConnectAsync(viewModel.Nodes[0], TestContext.Current.CancellationToken);
        OpenConnection? closed = null;
        viewModel.ConnectionClosed += value => closed = value;

        // Act
        await viewModel.DisconnectAsync(viewModel.Nodes[0], TestContext.Current.CancellationToken);

        // Assert
        closed.ShouldBe(connection);
        viewModel.Nodes.ShouldHaveSingleItem().State.ShouldBe(ConnectionState.Disconnected);
        await _client.Received(1).CloseAsync(connection!.ConnectionId, Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Deve manter a conexão aberta quando a transação pendente não é resolvida")]
    [Trait("Category", "Failed")]
    public async Task DisconnectAsync_BeforeDisconnectRefuses_ShouldKeepConnection()
    {
        // Arrange
        OpensWith(OpenResultFaker.Of("loja").Generate());
        var viewModel = await LoadedAsync();
        await viewModel.ConnectAsync(viewModel.Nodes[0], TestContext.Current.CancellationToken);
        viewModel.BeforeDisconnect = _ => Task.FromResult(false);

        // Act
        await viewModel.DisconnectAsync(viewModel.Nodes[0], TestContext.Current.CancellationToken);

        // Assert
        viewModel.ConnectionOf(_profile.Id).ShouldNotBeNull();
        await _client.DidNotReceiveWithAnyArgs().CloseAsync(default!, TestContext.Current.CancellationToken);
    }

    [Fact(DisplayName = "Deve salvar a conexão nova sem senha no perfil e mandar a senha ao servidor")]
    [Trait("Category", "Success")]
    public async Task NewConnectionAsync_Saved_ShouldStoreProfileAndUnlockPassword()
    {
        // Arrange
        var password = new Faker().Internet.Password();
        _dialogs.EditConnectionAsync(Arg.Any<ConnectionEditorViewModel>()).Returns(call =>
        {
            var editor = call.Arg<ConnectionEditorViewModel>();
            editor.Paste($"Host=db.local;Database=vendas;Username=ana;Password={password}");
            return true;
        });
        _client.UnlockAsync(Arg.Any<string>(), password, true, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<bool>>(true));
        var viewModel = await LoadedAsync();

        // Act
        await viewModel.NewConnectionAsync(TestContext.Current.CancellationToken);

        // Assert
        viewModel.Nodes.Count.ShouldBe(2);
        await _store.Received(1).SaveAsync(Arg.Is<ConnectionList>(list => list.Profiles.Count == 2 && list.Profiles[1].Host == "db.local"), Arg.Any<CancellationToken>());
        await _client.Received(1).UnlockAsync(viewModel.Profiles[1].Id, password, true, Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Deve apagar a conexão e a senha guardada quando confirmado")]
    [Trait("Category", "Success")]
    public async Task DeleteConnectionAsync_Confirmed_ShouldForgetAndRemove()
    {
        // Arrange
        var confirm = Substitute.For<Csharp.Editor.App.Infrastructure.IDialogService>();
        confirm.ConfirmAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>()).Returns(true);
        _client.ForgetAsync(_profile.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<bool>>(true));
        var viewModel = new DatabaseViewModel(_client, _store, _dialogs, confirm);
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        // Act
        await viewModel.DeleteConnectionAsync(viewModel.Nodes[0], TestContext.Current.CancellationToken);

        // Assert
        viewModel.IsEmpty.ShouldBeTrue();
        await _client.Received(1).ForgetAsync(_profile.Id, Arg.Any<CancellationToken>());
        await _store.Received(1).SaveAsync(Arg.Is<ConnectionList>(list => list.Profiles.Count == 0), Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Deve importar do OraView só as conexões que ainda não existem")]
    [Trait("Category", "Success")]
    public async Task ImportOraViewAsync_SomeKnown_ShouldAddOnlyNew()
    {
        // Arrange
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "connections.json");
        await File.WriteAllTextAsync(path, """
            {"version":1,"profiles":[
              {"id":"a","name":"Produção","endpoint":{"type":"address","host":"ora","port":1521,"serviceKind":"serviceName","service":"PRD"},"username":"app","color":"red","accessMode":"readWrite"},
              {"id":"b","name":"Teste","endpoint":{"type":"address","host":"ora","port":1521,"serviceKind":"serviceName","service":"TST"},"username":"app","color":"none","accessMode":"readWrite"}
            ]}
            """, TestContext.Current.CancellationToken);
        var viewModel = await LoadedAsync();
        await viewModel.ImportOraViewAsync(path, TestContext.Current.CancellationToken);

        // Act
        var added = await viewModel.ImportOraViewAsync(path, TestContext.Current.CancellationToken);

        // Assert
        added.ShouldBe(0);
        viewModel.Profiles.Select(profile => profile.Name).ShouldBe([_profile.Name, "Produção", "Teste"]);
        viewModel.Toasts.Items[^1].Message.ShouldBe("As conexões do OraView já estão aqui.");
    }

    [Fact(DisplayName = "Deve avisar quando o arquivo do OraView não puder ser lido")]
    [Trait("Category", "Failed")]
    public async Task ImportOraViewAsync_BrokenFile_ShouldWarn()
    {
        // Arrange
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, "connections.json");
        await File.WriteAllTextAsync(path, "{ quebrado", TestContext.Current.CancellationToken);
        var viewModel = await LoadedAsync();

        // Act
        var added = await viewModel.ImportOraViewAsync(path, TestContext.Current.CancellationToken);

        // Assert
        added.ShouldBe(0);
        viewModel.Toasts.Items[^1].Message.ShouldBe("Não consegui ler as conexões do OraView.");
    }

    [Fact(DisplayName = "Deve oferecer só as connection strings da solução que ainda não viraram conexão")]
    [Trait("Category", "Success")]
    public async Task FindInSolutionAsync_ExistingProfile_ShouldOfferOnlyNew()
    {
        // Arrange
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "appsettings.json"), $$$"""
            {"ConnectionStrings":{
              "Atual":"Host={{{_profile.Host}}};Port={{{_profile.Port}}};Database={{{_profile.Database}}};Username={{{_profile.Username}}}",
              "Nova":"Host=outro.local;Database=vendas;Username=ana;Password=segredo"}}
            """);
        var viewModel = await LoadedAsync();

        // Act
        await viewModel.FindInSolutionAsync(_directory, TestContext.Current.CancellationToken);

        // Assert
        viewModel.Found.ShouldHaveSingleItem().Name.ShouldBe("Nova");
        viewModel.HasFound.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve criar a conexão a partir da connection string, com a senha no cofre e sem repetir a oferta")]
    [Trait("Category", "Success")]
    public async Task CreateFromFoundAsync_Saved_ShouldUnlockPasswordAndHideOffer()
    {
        // Arrange
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "appsettings.json"), """{"ConnectionStrings":{"Vendas":"Host=outro.local;Database=vendas;Username=ana;Password=segredo"}}""");
        _dialogs.EditConnectionAsync(Arg.Any<ConnectionEditorViewModel>()).Returns(true);
        _client.UnlockAsync(Arg.Any<string>(), "segredo", true, Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<bool>>(true));
        var viewModel = await LoadedAsync();
        await viewModel.FindInSolutionAsync(_directory, TestContext.Current.CancellationToken);

        // Act
        await viewModel.CreateFromFoundAsync(viewModel.Found[0]);

        // Assert
        viewModel.Profiles.Count.ShouldBe(2);
        viewModel.Profiles[1].Name.ShouldBe("Vendas");
        viewModel.Found.ShouldBeEmpty();
        await _client.Received(1).UnlockAsync(viewModel.Profiles[1].Id, "segredo", true, Arg.Any<CancellationToken>());
        await _store.Received(1).SaveAsync(Arg.Is<ConnectionList>(list => list.Profiles[1].Options == null || !list.Profiles[1].Options!.Contains("segredo")), Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Deve usar sem perguntar a única conexão para o SQL do código, conectando se preciso")]
    [Trait("Category", "Success")]
    public async Task ChooseForCodeAsync_SingleProfile_ShouldConnectWithoutAsking()
    {
        // Arrange
        OpensWith(OpenResultFaker.Of("loja").Generate());
        var viewModel = await LoadedAsync();

        // Act
        var connection = await viewModel.ChooseForCodeAsync("ver o plano", TestContext.Current.CancellationToken);

        // Assert
        connection.ShouldNotBeNull().Profile.ShouldBe(_profile);
        await _dialogs.DidNotReceiveWithAnyArgs().ChooseConnectionAsync(default!, default!);
    }

    [Fact(DisplayName = "Deve perguntar a conexão quando há mais de uma aberta, e não fazer nada se cancelar")]
    [Trait("Category", "Failed")]
    public async Task ChooseForCodeAsync_TwoOpenCancelled_ShouldReturnNull()
    {
        // Arrange
        var other = ConnectionProfileFaker.Of(DatabaseKind.Oracle).Generate();
        _store.LoadAsync(Arg.Any<CancellationToken>()).Returns(new ConnectionList(ConnectionList.CurrentVersion, [_profile, other]));
        _client.OpenAsync(Arg.Any<ConnectionProfile>(), Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<Result<OpenResult>>(OpenResultFaker.Of("loja").Generate()));
        _dialogs.ChooseConnectionAsync(Arg.Any<IReadOnlyList<ConnectionProfile>>(), "abrir a tabela").Returns(Task.FromResult<ConnectionProfile?>(null));
        var viewModel = await LoadedAsync();
        await viewModel.ConnectAsync(viewModel.Nodes.First(node => node.Profile == _profile), TestContext.Current.CancellationToken);
        await viewModel.ConnectAsync(viewModel.Nodes.First(node => node.Profile == other), TestContext.Current.CancellationToken);

        // Act
        var connection = await viewModel.ChooseForCodeAsync("abrir a tabela", TestContext.Current.CancellationToken);

        // Assert
        connection.ShouldBeNull();
        await _dialogs.Received(1).ChooseConnectionAsync(Arg.Is<IReadOnlyList<ConnectionProfile>>(profiles => profiles.Count == 2), "abrir a tabela");
    }

    [Fact(DisplayName = "Deve avisar que falta conexão quando não há nenhuma para o SQL do código")]
    [Trait("Category", "Failed")]
    public async Task ChooseForCodeAsync_NoProfiles_ShouldShowToast()
    {
        // Arrange
        _store.LoadAsync(Arg.Any<CancellationToken>()).Returns(ConnectionList.Empty);
        var viewModel = await LoadedAsync();

        // Act
        var connection = await viewModel.ChooseForCodeAsync("ver o plano", TestContext.Current.CancellationToken);

        // Assert
        connection.ShouldBeNull();
        viewModel.Toasts.Items[^1].Message.ShouldBe("Crie uma conexão no painel Banco de dados para usar o SQL do código.");
    }

    [Fact(DisplayName = "Deve mostrar a falha ao listar num aviso flutuante, sem pôr o erro na árvore, e listar ao tentar de novo")]
    [Trait("Category", "Failed")]
    public async Task ToggleAsync_ObjectsFailed_ShouldShowToastAndAllowRetry()
    {
        // Arrange
        OpensWith(OpenResultFaker.Of("loja").Generate());
        var viewModel = await LoadedAsync();
        await viewModel.ActivateAsync(viewModel.Nodes[0], TestContext.Current.CancellationToken);
        var tables = viewModel.Nodes.First(node => node.Name == "Tabelas");
        var objects = SchemaObjectFaker.Of("loja", ObjectKind.Table).Generate(2);
        _client.ObjectsAsync(Arg.Any<string>(), "loja", ObjectKind.Table, Arg.Any<CancellationToken>()).Returns(
            Task.FromResult<Result<IReadOnlyList<SchemaObject>>>(Error.Failure("ORA-00942", DataCodes.QueryFailed)),
            Task.FromResult<Result<IReadOnlyList<SchemaObject>>>(objects));

        // Act
        await viewModel.ToggleAsync(tables, TestContext.Current.CancellationToken);
        var expandedAfterFailure = tables.IsExpanded;
        var messagesAfterFailure = viewModel.Nodes.Count(node => node.Kind == DatabaseNodeKind.Message);
        await viewModel.ToggleAsync(tables, TestContext.Current.CancellationToken);

        // Assert
        viewModel.Toasts.Items.ShouldHaveSingleItem().Message.ShouldBe("ORA-00942");
        expandedAfterFailure.ShouldBeFalse();
        messagesAfterFailure.ShouldBe(0);
        tables.IsExpanded.ShouldBeTrue();
        viewModel.Nodes.Count(node => node.Kind == DatabaseNodeKind.Object).ShouldBe(2);
    }

    [Fact(DisplayName = "Deve ler os schemas de novo na conexão já aberta quando a primeira leitura falhou")]
    [Trait("Category", "Failed")]
    public async Task ToggleAsync_SchemasFailed_ShouldAllowRetryWithoutReconnecting()
    {
        // Arrange
        OpensWith(OpenResultFaker.Of("loja").Generate());
        _client.SchemasAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(
            Task.FromResult<Result<IReadOnlyList<string>>>(Error.Failure("ORA-01013", DataCodes.QueryFailed)),
            Task.FromResult<Result<IReadOnlyList<string>>>(new List<string> { "loja" }));
        var viewModel = await LoadedAsync();
        var root = viewModel.Nodes[0];

        // Act
        await viewModel.ToggleAsync(root, TestContext.Current.CancellationToken);
        var expandedAfterFailure = root.IsExpanded;
        await viewModel.ToggleAsync(root, TestContext.Current.CancellationToken);

        // Assert
        expandedAfterFailure.ShouldBeFalse();
        viewModel.Toasts.Items.ShouldHaveSingleItem().Message.ShouldBe("ORA-01013");
        viewModel.Nodes.ShouldContain(node => node.Kind == DatabaseNodeKind.Schema && node.Name == "loja");
        await _client.Received(1).OpenAsync(_profile, Arg.Any<CancellationToken>());
    }
}