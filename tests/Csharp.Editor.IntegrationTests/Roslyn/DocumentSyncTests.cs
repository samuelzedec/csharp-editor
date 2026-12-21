using Csharp.Editor.Core.Text;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Protocol.Lsp.Documents;

namespace Csharp.Editor.IntegrationTests.Roslyn;

[Collection(LanguageServerCollection.Name)]
public sealed class DocumentSyncTests(LanguageServerFixture fixture)
{
    [Fact(DisplayName = "Deve reabrir os documentos abertos quando o servidor reiniciar")]
    [Trait("Category", "Failed")]
    public async Task ServerRestart_WithOpenDocument_ShouldReopenIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var workspace = SampleWorkspace.Copy("SampleSolution");
        await using var sync = new DocumentSyncFeature();
        await using var host = fixture.CreateHost(sync);
        await host.OpenAsync(workspace.PathOf("SampleSolution.slnx"), cancellationToken);
        await LanguageServerFixture.WaitForStatusAsync(host, ServerStatus.Ready, cancellationToken);
        var file = workspace.PathOf("src", "Sample.Domain", "Orders", "Order.cs");
        var uri = DocumentUri.FromFilePath(file);
        sync.Open(uri, "csharp", await File.ReadAllTextAsync(file, cancellationToken));
        sync.Change(uri, 2, [new TextChange(new TextRange(new TextPosition(0, 0), new TextPosition(0, 0)), "// editado\n")]);
        await sync.FlushAsync();

        // Act
        System.Diagnostics.Process.GetProcessById(host.ServerProcessId!.Value).Kill(entireProcessTree: true);
        await LanguageServerFixture.WaitForStatusAsync(host, ServerStatus.Error, cancellationToken);
        await LanguageServerFixture.WaitForStatusAsync(host, ServerStatus.Ready, cancellationToken);

        // Assert
        var deadline = DateTime.UtcNow.AddSeconds(15);
        var opens = 0;
        while (DateTime.UtcNow < deadline && (opens = CountDidOpen(uri)) < 2)
            await Task.Delay(200, cancellationToken);

        opens.ShouldBeGreaterThanOrEqualTo(2, fixture.TraceTail());
        (await sync.SnapshotAsync())[uri].Version.ShouldBe(2);
    }

    private int CountDidOpen(DocumentUri uri)
    {
        var path = Path.Combine(fixture.LogsDirectory, Csharp.Editor.Protocol.Tracing.FileProtocolTrace.FileName);
        if (!File.Exists(path))
            return 0;

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n').Count(line => line.Contains("textDocument/didOpen", StringComparison.Ordinal) && line.Contains(uri.Value, StringComparison.Ordinal));
    }
}