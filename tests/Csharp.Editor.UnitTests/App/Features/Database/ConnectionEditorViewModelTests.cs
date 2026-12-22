using Csharp.Editor.App.Features.Database;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;
using Csharp.Editor.Protocol.Data;
using Csharp.Editor.UnitTests.Fakers.Core;

using NSubstitute;

namespace Csharp.Editor.UnitTests.App.Features.Database;

public sealed class ConnectionEditorViewModelTests
{
    private readonly IDataClient _client = Substitute.For<IDataClient>();

    [Fact(DisplayName = "Deve preencher os campos e a senha ao colar uma connection string")]
    [Trait("Category", "Success")]
    public void ConnectionString_Pasted_ShouldFillFields()
    {
        // Arrange
        var editor = new ConnectionEditorViewModel(_client);

        // Act
        editor.ConnectionString = "User Id=HR;Password=segredo;Data Source=ora.local:1521/ORCLPDB1";

        // Assert
        editor.Kind.Value.ShouldBe(DatabaseKind.Oracle);
        (editor.Host, editor.Port, editor.Database, editor.Username, editor.Password).ShouldBe(("ora.local", "1521", "ORCLPDB1", "HR", "segredo"));
        editor.Name.ShouldBe("ORCLPDB1 em ora.local");
        editor.DatabaseLabel.ShouldBe("Serviço");
        editor.StatusIsError.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve dizer o problema quando a connection string colada não for reconhecida")]
    [Trait("Category", "Failed")]
    public void ConnectionString_Unknown_ShouldShowError()
    {
        // Arrange
        var editor = new ConnectionEditorViewModel(_client);

        // Act
        editor.ConnectionString = "nada a ver";

        // Assert
        editor.StatusIsError.ShouldBeTrue();
        editor.Status.ShouldNotBeNull();
    }

    [Fact(DisplayName = "Deve trocar a porta padrão ao trocar o banco quando ela não foi mudada")]
    [Trait("Category", "Success")]
    public void Kind_Changed_ShouldSwapDefaultPort()
    {
        // Arrange
        var editor = new ConnectionEditorViewModel(_client);

        // Act
        editor.Kind = editor.KindOptions.First(option => option.Value == DatabaseKind.Oracle);

        // Assert
        editor.Port.ShouldBe("1521");
    }

    [Fact(DisplayName = "Deve montar o perfil sem senha, mantendo o id ao editar")]
    [Trait("Category", "Success")]
    public void Build_Existing_ShouldKeepIdAndNeverCarryPassword()
    {
        // Arrange
        var existing = ConnectionProfileFaker.Of(DatabaseKind.PostgreSql).Generate() with { Port = 5432 };
        var editor = new ConnectionEditorViewModel(_client, existing) { Password = "segredo" };
        editor.Access = editor.AccessOptions.First(option => option.Value == AccessMode.ReadOnly);

        // Act
        var profile = editor.Build().Value.ShouldNotBeNull();

        // Assert
        profile.ShouldBe(existing with { Access = AccessMode.ReadOnly });
        profile.ToString().ShouldNotContain("segredo");
    }

    [Theory(DisplayName = "Deve recusar o perfil quando faltar um campo obrigatório")]
    [Trait("Category", "Failed")]
    [InlineData("", "localhost", "5432", "app", "ana", "Dê um nome à conexão.")]
    [InlineData("Local", "", "5432", "app", "ana", "Informe o host.")]
    [InlineData("Local", "localhost", "99999", "app", "ana", "A porta vai de 1 a 65535.")]
    [InlineData("Local", "localhost", "5432", "", "ana", "Informe o banco.")]
    [InlineData("Local", "localhost", "5432", "app", "", "Informe o usuário.")]
    public void Build_MissingField_ShouldFail(string name, string host, string port, string database, string username, string message)
    {
        // Arrange
        var editor = new ConnectionEditorViewModel(_client) { Name = name, Host = host, Port = port, Database = database, Username = username };

        // Act
        var result = editor.Build();

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Message.ShouldBe(message);
    }

    [Fact(DisplayName = "Deve mostrar a versão do servidor quando o teste conectar")]
    [Trait("Category", "Success")]
    public async Task TestAsync_Connected_ShouldShowVersion()
    {
        // Arrange
        _client.TestAsync(Arg.Any<ConnectionProfile>(), "segredo", Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<ServerInfo>>(new ServerInfo("PostgreSQL 17.2", "PostgreSQL 17.2 on aarch64")));
        var editor = new ConnectionEditorViewModel(_client) { Name = "Local", Database = "app", Username = "ana", Password = "segredo" };

        // Act
        await editor.TestAsync(TestContext.Current.CancellationToken);

        // Assert
        editor.Status.ShouldBe("Conectou: PostgreSQL 17.2");
        editor.IsTesting.ShouldBeFalse();
    }
}