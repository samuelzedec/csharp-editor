using Csharp.Editor.App.Features.Database;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Persistence;
using Csharp.Editor.Core.Data;
using Csharp.Editor.UnitTests.Fakers.Core;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.UnitTests.App.Features.Database;

public sealed class ConnectionStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"connections-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private ConnectionStore Store() => new(new JsonFileStore(NullLogger<JsonFileStore>.Instance), new AppPaths { UserDataDirectory = _directory });

    [Fact(DisplayName = "Deve gravar e ler as conexões com os enums por nome e sem senha")]
    [Trait("Category", "Success")]
    public async Task SaveAsync_Profiles_ShouldRoundTripWithoutSecrets()
    {
        // Arrange
        var profile = ConnectionProfileFaker.Of(DatabaseKind.Oracle).Generate() with { Access = AccessMode.ConfirmWrites, Color = ConnectionColor.Red };
        var list = ConnectionList.Empty.Save(profile);

        // Act
        await Store().SaveAsync(list, TestContext.Current.CancellationToken);
        var loaded = await Store().LoadAsync(TestContext.Current.CancellationToken);
        var json = await File.ReadAllTextAsync(Path.Combine(_directory, "connections.json"), TestContext.Current.CancellationToken);

        // Assert
        loaded.Profiles.ShouldHaveSingleItem().ShouldBe(profile);
        json.ShouldContain("\"access\": \"ConfirmWrites\"");
        json.ShouldNotContain("password", Case.Insensitive);
    }

    [Fact(DisplayName = "Deve começar vazio quando o arquivo não existir")]
    [Trait("Category", "Failed")]
    public async Task LoadAsync_MissingFile_ShouldBeEmpty()
    {
        // Act
        var loaded = await Store().LoadAsync(TestContext.Current.CancellationToken);

        // Assert
        loaded.Profiles.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve trocar a conexão de mesmo id no lugar e tirar pelo id")]
    [Trait("Category", "Success")]
    public void Save_ExistingId_ShouldReplaceInPlace()
    {
        // Arrange
        var profiles = ConnectionProfileFaker.Of(DatabaseKind.PostgreSql).Generate(2);
        var list = ConnectionList.Empty.Save(profiles[0]).Save(profiles[1]);

        // Act
        var renamed = list.Save(profiles[0] with { Name = "Renomeada" }).Remove(profiles[1].Id);

        // Assert
        renamed.Profiles.ShouldHaveSingleItem().Name.ShouldBe("Renomeada");
    }
}