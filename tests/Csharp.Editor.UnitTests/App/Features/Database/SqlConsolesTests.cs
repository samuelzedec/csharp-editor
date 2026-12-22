using System.Text;

using Csharp.Editor.App.Features.Database;
using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Data;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Data;
using Csharp.Editor.UnitTests.Fakers.Core;

using NSubstitute;

namespace Csharp.Editor.UnitTests.App.Features.Database;

public sealed class SqlConsolesTests : IDisposable
{
    private readonly IDataClient _client = Substitute.For<IDataClient>();
    private readonly IConnectionStore _store = Substitute.For<IConnectionStore>();
    private readonly IDatabaseDialogs _dialogs = Substitute.For<IDatabaseDialogs>();
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"consoles-{Guid.NewGuid():N}");
    private readonly ConnectionProfile _profile = ConnectionProfileFaker.Of(DatabaseKind.PostgreSql).Generate();

    public SqlConsolesTests() =>
        _store.LoadAsync(Arg.Any<CancellationToken>()).Returns(new ConnectionList(ConnectionList.CurrentVersion, [_profile]));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private async Task<SqlConsoles> ConsolesAsync()
    {
        var database = new DatabaseViewModel(_client, _store, _dialogs);
        await database.LoadAsync(TestContext.Current.CancellationToken);
        return new SqlConsoles(new AppPaths { UserDataDirectory = _directory }, database, new ResultsViewModel(_client, _dialogs));
    }

    private static EditorDocumentViewModel Document(string path, string text, TextPosition caret, TextRange? selection = null) =>
        new(path, text, Encoding.UTF8) { Caret = caret, Selection = selection };

    [Fact(DisplayName = "Deve criar o console da conexão uma vez e reaproveitar o mesmo arquivo depois")]
    [Trait("Category", "Success")]
    public async Task EnsureFileAsync_TwoCalls_ShouldReuseFile()
    {
        // Arrange
        var consoles = await ConsolesAsync();

        // Act
        var first = await consoles.EnsureFileAsync(_profile, TestContext.Current.CancellationToken);
        var second = await consoles.EnsureFileAsync(_profile, TestContext.Current.CancellationToken);

        // Assert
        second.ShouldBe(first);
        Path.GetExtension(first).ShouldBe(".sql");
        (await File.ReadAllTextAsync(first, TestContext.Current.CancellationToken)).ShouldStartWith($"-- Console de {_profile.Name}");
    }

    [Fact(DisplayName = "Deve reconhecer o perfil do console pela pasta do arquivo")]
    [Trait("Category", "Success")]
    public async Task ProfileOf_ConsoleFile_ShouldReturnProfile()
    {
        // Arrange
        var consoles = await ConsolesAsync();
        var path = await consoles.EnsureFileAsync(_profile, TestContext.Current.CancellationToken);

        // Act
        var profile = consoles.ProfileOf(Document(path, string.Empty, new TextPosition(0, 0)));

        // Assert
        profile.ShouldBe(_profile);
        consoles.Handles(Document(path, string.Empty, new TextPosition(0, 0))).ShouldBeTrue();
    }

    [Fact(DisplayName = "Não deve tratar como console um .sql fora da pasta de consoles")]
    [Trait("Category", "Failed")]
    public async Task ProfileOf_OtherSqlFile_ShouldReturnNull()
    {
        // Arrange
        var consoles = await ConsolesAsync();

        // Act
        var profile = consoles.ProfileOf(Document(Path.Combine(_directory, "projeto", "migracao.sql"), string.Empty, new TextPosition(0, 0)));

        // Assert
        profile.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve executar só a instrução do cursor quando não há seleção")]
    [Trait("Category", "Success")]
    public async Task StatementsAsync_Caret_ShouldReturnStatementAtCaret()
    {
        // Arrange
        var document = Document("c.sql", "select 1;\nselect 2;\nselect 3;", new TextPosition(1, 3));

        // Act
        var statements = await SqlConsoles.StatementsAsync(document, DatabaseKind.PostgreSql, script: false);

        // Assert
        statements.ShouldHaveSingleItem().ShouldBe("select 2");
    }

    [Fact(DisplayName = "Deve executar as instruções da seleção quando há seleção")]
    [Trait("Category", "Success")]
    public async Task StatementsAsync_Selection_ShouldReturnSelectedStatements()
    {
        // Arrange
        var document = Document("c.sql", "select 1;\nselect 2;\nselect 3;", new TextPosition(2, 0), new TextRange(new TextPosition(1, 0), new TextPosition(2, 9)));

        // Act
        var statements = await SqlConsoles.StatementsAsync(document, DatabaseKind.PostgreSql, script: false);

        // Assert
        statements.ShouldBe(["select 2", "select 3"]);
    }

    [Fact(DisplayName = "Deve executar todas as instruções no modo script")]
    [Trait("Category", "Success")]
    public async Task StatementsAsync_Script_ShouldReturnAll()
    {
        // Arrange
        var document = Document("c.sql", "select 1;\nselect 2;\nselect 3;", new TextPosition(0, 0));

        // Act
        var statements = await SqlConsoles.StatementsAsync(document, DatabaseKind.PostgreSql, script: true);

        // Assert
        statements.Count.ShouldBe(3);
    }

    [Fact(DisplayName = "Não deve completar sem a conexão aberta, para não pedir senha enquanto digita")]
    [Trait("Category", "Failed")]
    public async Task CompleteAsync_ClosedConnection_ShouldBeEmpty()
    {
        // Arrange
        var consoles = await ConsolesAsync();
        var path = await consoles.EnsureFileAsync(_profile, TestContext.Current.CancellationToken);

        // Act
        var list = await consoles.CompleteAsync(Document(path, "select * from c", new TextPosition(0, 15)), 15, explicitRequest: true, TestContext.Current.CancellationToken);

        // Assert
        list.Items.ShouldBeEmpty();
        await _client.DidNotReceiveWithAnyArgs().OpenAsync(default!, TestContext.Current.CancellationToken);
    }
}