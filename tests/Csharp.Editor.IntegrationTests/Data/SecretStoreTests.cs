using Csharp.Editor.Data.Secrets;

namespace Csharp.Editor.IntegrationTests.Data;

/// <summary>
/// Cofre de verdade do sistema, só com <c>CSHARP_EDITOR_SECRET_STORE_TESTS=1</c>: grava, lê e apaga um item de teste
/// no Keychain, no Credential Manager ou no libsecret da máquina.
/// </summary>
public sealed class SecretStoreTests
{
    private const string EnvironmentVariable = "CSHARP_EDITOR_SECRET_STORE_TESTS";
    private const string Reason = $"Defina {EnvironmentVariable}=1 para gravar um item de teste no cofre do sistema.";

    public static bool IsEnabled => Environment.GetEnvironmentVariable(EnvironmentVariable) == "1";

    [Fact(DisplayName = "Deve guardar, trocar, ler e apagar a senha no cofre do sistema", Skip = Reason, SkipUnless = nameof(IsEnabled))]
    [Trait("Category", "Success")]
    public void Store_WriteReadDelete_ShouldRoundTrip()
    {
        // Arrange
        var store = SecretStores.ForCurrentSystem();
        var key = "tests-" + Guid.NewGuid().ToString("n");
        var first = new Faker().Internet.Password() + "çã€";
        var second = new Faker().Internet.Password();

        // Act
        var written = store.Write(key, first);
        var replaced = store.Write(key, second);
        var read = store.Read(key);
        var deleted = store.Delete(key);
        var afterDelete = store.Read(key);

        // Assert
        written.IsSuccess.ShouldBeTrue(written.IsFailure ? written.Error.Message : null);
        replaced.IsSuccess.ShouldBeTrue();
        read.Value.ShouldBe(second);
        deleted.IsSuccess.ShouldBeTrue();
        afterDelete.Value.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve ler nulo quando não há senha guardada", Skip = Reason, SkipUnless = nameof(IsEnabled))]
    [Trait("Category", "Failed")]
    public void Read_Missing_ShouldBeNull()
    {
        // Act
        var read = SecretStores.ForCurrentSystem().Read("tests-" + Guid.NewGuid().ToString("n"));

        // Assert
        read.IsSuccess.ShouldBeTrue();
        read.Value.ShouldBeNull();
    }
}