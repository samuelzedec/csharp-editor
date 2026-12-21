using System.Text.Json;

using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Lsp.Files;
using Csharp.Editor.Protocol.Lsp.Messages;
using Csharp.Editor.UnitTests.Protocol.Infrastructure;

namespace Csharp.Editor.UnitTests.Protocol.Lsp.Files;

public sealed class FileWatchingFeatureTests : IAsyncDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"watch-{Guid.NewGuid():N}");
    private readonly InMemoryServer _server = new();
    private readonly FileWatchingFeature _feature = new() { BatchDelay = TimeSpan.FromMilliseconds(150) };

    public FileWatchingFeatureTests() => Directory.CreateDirectory(_directory);

    private CancellationToken Token => TestContext.Current.CancellationToken;

    private RegistrationParams Registration(string id, string pattern) => JsonSerializer.Deserialize(
        $$$$"""{"registrations":[{"id":"{{{{id}}}}","method":"workspace/didChangeWatchedFiles","registerOptions":{"watchers":[{"globPattern":{"baseUri":"{{{{DocumentUri.FromFilePath(_directory).Value}}}}","pattern":"{{{{pattern}}}}"}}]}}]}""",
        LspJsonContext.Default.RegistrationParams)!;

    private async Task<JsonElement> ReceiveChangesAsync()
    {
        while (true)
        {
            var message = await _server.ReceiveAsync(Token).WaitAsync(TimeSpan.FromSeconds(10), Token);
            if (message.GetProperty("method").GetString() == FileWatchingFeature.Method)
                return message.GetProperty("params").GetProperty("changes");
        }
    }

    [Fact(DisplayName = "Deve avisar o servidor só dos arquivos do padrão, em lote")]
    [Trait("Category", "Success")]
    public async Task Registration_FilesChanged_ShouldSendMatchingBatch()
    {
        // Arrange
        _server.Client.Start();
        await _feature.OnSessionReadyAsync(_server.Client, Token);
        _feature.OnRegistrations(Registration("r1", "{**/*.cs}"));
        Directory.CreateDirectory(Path.Combine(_directory, "sub"));

        // Act
        await File.WriteAllTextAsync(Path.Combine(_directory, "sub", "A.cs"), "class A {}", Token);
        await File.WriteAllTextAsync(Path.Combine(_directory, "notas.txt"), "ignorado", Token);
        var changes = await ReceiveChangesAsync();

        // Assert
        var uris = changes.EnumerateArray().Select(change => change.GetProperty("uri").GetString()!).ToList();
        uris.ShouldContain(uri => uri.EndsWith("/sub/A.cs", StringComparison.Ordinal));
        uris.ShouldNotContain(uri => uri.EndsWith("notas.txt", StringComparison.Ordinal));
        uris.Distinct().Count().ShouldBe(uris.Count);
        changes.EnumerateArray().First(change => change.GetProperty("uri").GetString()!.EndsWith("/sub/A.cs", StringComparison.Ordinal))
            .GetProperty("type").GetInt32().ShouldBe(1);
    }

    [Fact(DisplayName = "Deve compartilhar o watcher da pasta e soltar quando o último registro sai")]
    [Trait("Category", "Success")]
    public void Unregister_LastRegistration_ShouldStopWatching()
    {
        // Arrange
        _feature.OnRegistrations(Registration("r1", "{**/*.cs}"));
        _feature.OnRegistrations(Registration("r2", "{**/*.csproj}"));
        var shared = _feature.WatchedDirectories.Count;

        // Act
        _feature.OnUnregistrations(new UnregistrationParams { Unregisterations = [new Unregistration { Id = "r1", Method = FileWatchingFeature.Method }] });
        var afterFirst = _feature.WatchedDirectories.Count;
        _feature.OnUnregistrations(new UnregistrationParams { Unregisterations = [new Unregistration { Id = "r2", Method = FileWatchingFeature.Method }] });

        // Assert
        shared.ShouldBe(1);
        afterFirst.ShouldBe(1);
        _feature.WatchedDirectories.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve ignorar registro de pasta que não existe")]
    [Trait("Category", "Failed")]
    public void Registration_MissingDirectory_ShouldNotWatch()
    {
        // Arrange
        Directory.Delete(_directory);

        // Act
        _feature.OnRegistrations(Registration("r1", "*.dll"));

        // Assert
        _feature.WatchedDirectories.ShouldBeEmpty();
    }

    public async ValueTask DisposeAsync()
    {
        await _feature.DisposeAsync();
        await _server.DisposeAsync();
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }
}