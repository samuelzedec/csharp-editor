using Csharp.Editor.Core.Data;
using Csharp.Editor.Data;
using Csharp.Editor.Data.Secrets;
using Csharp.Editor.UnitTests.Fakers.Core;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.UnitTests.Data;

public sealed class DataServiceTests
{
    [Fact(DisplayName = "Deve pedir a senha quando não houver nenhuma guardada")]
    [Trait("Category", "Failed")]
    public async Task OpenAsync_NoPassword_ShouldAskForIt()
    {
        // Arrange
        await using var service = new DataService(DataService.DefaultEngines, new MemorySecretStore(), NullLogger<DataService>.Instance);
        var profile = ConnectionProfileFaker.Of(DatabaseKind.PostgreSql).Generate();

        // Act
        var opened = await service.OpenAsync(profile, TestContext.Current.CancellationToken);

        // Assert
        opened.IsFailure.ShouldBeTrue();
        opened.Error.Code.ShouldBe(DataCodes.NeedsPassword);
    }

    [Fact(DisplayName = "Deve guardar no cofre quando pedir para lembrar a senha")]
    [Trait("Category", "Success")]
    public async Task Unlock_Remember_ShouldWriteSecret()
    {
        // Arrange
        var secrets = new MemorySecretStore();
        await using var service = new DataService(DataService.DefaultEngines, secrets, NullLogger<DataService>.Instance);
        var profileId = new Faker().Random.Guid().ToString("n");
        var password = new Faker().Internet.Password();

        // Act
        var remembered = service.Unlock(profileId, password, remember: true);

        // Assert
        remembered.Value.ShouldBeTrue();
        secrets.Read(profileId).Value.ShouldBe(password);
    }

    [Fact(DisplayName = "Deve tirar a senha do cofre quando não pedir para lembrar")]
    [Trait("Category", "Success")]
    public async Task Unlock_DoNotRemember_ShouldDeleteStoredSecret()
    {
        // Arrange
        var secrets = new MemorySecretStore();
        var profileId = new Faker().Random.Guid().ToString("n");
        secrets.Write(profileId, new Faker().Internet.Password());
        await using var service = new DataService(DataService.DefaultEngines, secrets, NullLogger<DataService>.Instance);

        // Act
        var remembered = service.Unlock(profileId, new Faker().Internet.Password(), remember: false);

        // Assert
        remembered.Value.ShouldBeFalse();
        secrets.Read(profileId).Value.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve avisar que não lembrou quando o sistema não tiver cofre")]
    [Trait("Category", "Failed")]
    public async Task Unlock_NoSecretStore_ShouldNotRemember()
    {
        // Arrange
        await using var service = new DataService(DataService.DefaultEngines, new MemorySecretStore(available: false), NullLogger<DataService>.Instance);

        // Act
        var remembered = service.Unlock(new Faker().Random.Guid().ToString("n"), new Faker().Internet.Password(), remember: true);

        // Assert
        remembered.IsSuccess.ShouldBeTrue();
        remembered.Value.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve responder conexão desconhecida para id que não está aberto")]
    [Trait("Category", "Failed")]
    public async Task WithAsync_UnknownConnection_ShouldFail()
    {
        // Arrange
        await using var service = new DataService(DataService.DefaultEngines, new MemorySecretStore(), NullLogger<DataService>.Instance);

        // Act
        var result = await service.WithAsync(new Faker().Random.Guid().ToString("n"), connection => connection.SchemasAsync(TestContext.Current.CancellationToken));

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(DataCodes.UnknownConnection);
    }

    [Fact(DisplayName = "Deve anunciar os dois bancos com o que cada um tem")]
    [Trait("Category", "Success")]
    public async Task Engines_Default_ShouldListOracleAndPostgres()
    {
        // Arrange
        await using var service = new DataService(DataService.DefaultEngines, new MemorySecretStore(), NullLogger<DataService>.Instance);

        // Act
        var engines = service.Engines;

        // Assert
        engines.Select(engine => engine.Kind).ShouldBe([DatabaseKind.Oracle, DatabaseKind.PostgreSql]);
        engines.Single(engine => engine.Kind == DatabaseKind.PostgreSql).ObjectKinds.ShouldNotContain(ObjectKind.Package);
    }
}