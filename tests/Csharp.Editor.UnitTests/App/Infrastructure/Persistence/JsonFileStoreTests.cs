using Csharp.Editor.App.Features.Explorer;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Persistence;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.UnitTests.App.Infrastructure.Persistence;

public sealed class JsonFileStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"store-{Guid.NewGuid():N}");
    private readonly JsonFileStore _store = new(NullLogger<JsonFileStore>.Instance);

    [Fact(DisplayName = "Deve gravar e ler o estado do explorer sem deixar arquivo temporário")]
    [Trait("Category", "Success")]
    public async Task WriteAsync_ThenRead_ShouldRoundTripAtomically()
    {
        // Arrange
        var stateStore = new ExplorerStateStore(_store, new AppPaths { UserDataDirectory = _directory });

        // Act
        await stateStore.SaveAsync(new ExplorerState(ExplorerMode.FileSystem), TestContext.Current.CancellationToken);
        var loaded = await stateStore.LoadAsync(TestContext.Current.CancellationToken);

        // Assert
        loaded.Mode.ShouldBe(ExplorerMode.FileSystem);
        Directory.GetFiles(_directory).Select(Path.GetFileName).ShouldBe(["explorer-state.json"]);
        (await File.ReadAllTextAsync(Path.Combine(_directory, "explorer-state.json"), TestContext.Current.CancellationToken)).ShouldContain("\"fileSystem\"", Case.Insensitive);
    }

    [Fact(DisplayName = "Deve usar o padrão quando o arquivo de estado não existir")]
    [Trait("Category", "Failed")]
    public async Task LoadAsync_MissingFile_ShouldReturnDefault()
    {
        // Arrange
        var stateStore = new ExplorerStateStore(_store, new AppPaths { UserDataDirectory = _directory });

        // Act
        var loaded = await stateStore.LoadAsync(TestContext.Current.CancellationToken);

        // Assert
        loaded.ShouldBe(ExplorerState.Default);
    }

    [Fact(DisplayName = "Deve usar o padrão quando o arquivo de estado estiver corrompido")]
    [Trait("Category", "Failed")]
    public async Task LoadAsync_CorruptedFile_ShouldReturnDefault()
    {
        // Arrange
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(Path.Combine(_directory, "explorer-state.json"), "{ nao é json", TestContext.Current.CancellationToken);
        var stateStore = new ExplorerStateStore(_store, new AppPaths { UserDataDirectory = _directory });

        // Act
        var loaded = await stateStore.LoadAsync(TestContext.Current.CancellationToken);

        // Assert
        loaded.ShouldBe(ExplorerState.Default);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }
}