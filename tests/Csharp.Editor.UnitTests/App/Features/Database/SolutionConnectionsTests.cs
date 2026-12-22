using Csharp.Editor.App.Features.Database;
using Csharp.Editor.Core.Data;

namespace Csharp.Editor.UnitTests.App.Features.Database;

public sealed class SolutionConnectionsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"solution-connections-{Guid.NewGuid():N}");

    public SolutionConnectionsTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string relative, string content)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    [Fact(DisplayName = "Deve ler as connection strings de banco dos appsettings, com comentário e vírgula sobrando")]
    [Trait("Category", "Success")]
    public async Task FindAsync_AppSettings_ShouldReadDatabaseStrings()
    {
        // Arrange
        Write("src/Api/appsettings.json", """
            {
              // comentário
              "ConnectionStrings": { "Loja": "Host=db.local;Database=loja;Username=app;Password=x", },
            }
            """);
        Write("src/Api/appsettings.Development.json", """{"ConnectionStrings":{"Legado":"User Id=leg;Data Source=ora.local:1521/LEG","Cache":"localhost:6379","Vazia":""}}""");

        // Act
        var found = await SolutionConnections.FindAsync(_root, TestContext.Current.CancellationToken);

        // Assert
        found.Select(item => (item.Name, item.Parsed.Kind, item.File)).ShouldBe(
        [
            ("Loja", DatabaseKind.PostgreSql, Path.Combine("src", "Api", "appsettings.json")),
            ("Legado", DatabaseKind.Oracle, Path.Combine("src", "Api", "appsettings.Development.json")),
        ], ignoreOrder: true);
        found.Single(item => item.Name == "Loja").Parsed.Password.ShouldBe("x");
        found.Single(item => item.Name == "Legado").Detail.ShouldBe("Oracle, Api/appsettings.Development.json");
    }

    [Fact(DisplayName = "Deve ignorar bin, obj, pastas ocultas e JSON inválido")]
    [Trait("Category", "Failed")]
    public async Task FindAsync_BuildOutputAndBrokenJson_ShouldSkip()
    {
        // Arrange
        const string settings = """{"ConnectionStrings":{"Loja":"Host=db.local;Database=loja;Username=app"}}""";
        Write("src/Api/bin/Debug/appsettings.json", settings);
        Write("src/Api/obj/appsettings.json", settings);
        Write(".git/appsettings.json", settings);
        Write("src/Api/appsettings.json", "{ isto não é json");

        // Act
        var found = await SolutionConnections.FindAsync(_root, TestContext.Current.CancellationToken);

        // Assert
        found.ShouldBeEmpty();
    }
}