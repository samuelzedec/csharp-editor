using System.Text.Json;

using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Lsp.Diagnostics;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Lsp.Messages;
using Csharp.Editor.UnitTests.Protocol.Infrastructure;

namespace Csharp.Editor.UnitTests.Protocol.Lsp;

public sealed class DiagnosticsFeatureTests
{
    private static readonly DocumentUri Uri = DocumentUri.FromFilePath(Path.Combine(Path.GetTempPath(), "Greeter.cs"));

    private static RegistrationParams Registrations(string json) =>
        JsonSerializer.Deserialize("""{"registrations":[""" + json + "]}", LspJsonContext.Default.RegistrationParams)!;

    [Fact(DisplayName = "Deve puxar diagnostics do documento por provider depois do didOpen e avisar a UI")]
    [Trait("Category", "Success")]
    public async Task DocumentOpened_ShouldPullEachProviderAndPublish()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var server = new InMemoryServer();
        await using var sync = new DocumentSyncFeature();
        await using var diagnostics = new DiagnosticsFeature(sync, debounce: TimeSpan.Zero);
        diagnostics.Configure(server.Client);
        server.Client.Start();
        diagnostics.OnRegistrations(Registrations("""
            {"id":"1","method":"textDocument/diagnostic","registerOptions":{"identifier":"syntax","workspaceDiagnostics":false}},
            {"id":"2","method":"textDocument/diagnostic","registerOptions":{"identifier":"enc","workspaceDiagnostics":true}}
            """));
        var published = new TaskCompletionSource<IReadOnlyList<EditorDiagnostic>>(TaskCreationOptions.RunContinuationsAsynchronously);
        diagnostics.DiagnosticsChanged += (_, items) => published.TrySetResult(items);
        await sync.OnSessionReadyAsync(server.Client, cancellationToken);
        await diagnostics.OnSessionReadyAsync(server.Client, cancellationToken);

        // Act
        sync.Open(Uri, "csharp", "class A {}");
        var didOpen = await server.ReceiveAsync(cancellationToken);
        var pull = await server.ReceiveAsync(cancellationToken);
        await server.SendAsync($$$"""
            {"jsonrpc":"2.0","id":{{{pull.GetProperty("id").GetRawText()}}},"result":{"kind":"full","resultId":"r1","items":[
              {"range":{"start":{"line":0,"character":6},"end":{"line":0,"character":7}},"severity":1,"code":"CS0103","message":"nome"}]}}
            """, cancellationToken);
        var items = await InMemoryServer.WithTimeout(published.Task, cancellationToken);

        // Assert
        didOpen.GetProperty("method").GetString().ShouldBe("textDocument/didOpen");
        pull.GetProperty("method").GetString().ShouldBe("textDocument/diagnostic");
        pull.GetProperty("params").GetProperty("identifier").GetString().ShouldBe("syntax");
        var diagnostic = items.ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe("CS0103");
        diagnostic.Severity.ShouldBe(DiagnosticSeverity.Error);
        diagnostic.Range.Start.ShouldBe(new TextPosition(0, 6));
    }

    [Fact(DisplayName = "Deve aceitar publishDiagnostics e limpar tudo quando a sessão terminar")]
    [Trait("Category", "Success")]
    public async Task PublishDiagnostics_ThenSessionEnded_ShouldStoreAndClear()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var server = new InMemoryServer();
        await using var sync = new DocumentSyncFeature();
        await using var diagnostics = new DiagnosticsFeature(sync);
        diagnostics.Configure(server.Client);
        server.Client.Start();
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        diagnostics.DiagnosticsChanged += (_, items) =>
        {
            if (items.Count > 0)
                received.TrySetResult();
        };

        // Act
        await server.SendAsync($$$"""
            {"jsonrpc":"2.0","method":"textDocument/publishDiagnostics","params":{"uri":"{{{Uri.Value}}}","diagnostics":[
              {"range":{"start":{"line":1,"character":0},"end":{"line":1,"character":3}},"severity":2,"code":8602,"message":"nulo"}]}}
            """, cancellationToken);
        await InMemoryServer.WithTimeout(received.Task.ContinueWith(_ => true, cancellationToken), cancellationToken);
        var before = diagnostics.Snapshot();
        diagnostics.OnSessionEnded();

        // Assert
        var diagnostic = before[Uri].ShouldHaveSingleItem();
        diagnostic.Code.ShouldBe("8602");
        diagnostic.Severity.ShouldBe(DiagnosticSeverity.Warning);
        diagnostics.Snapshot().ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve ignorar registros de providers de outras linguagens e de Hot Reload")]
    [Trait("Category", "Failed")]
    public async Task OnRegistrations_IgnoredProviders_ShouldNotPull()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var server = new InMemoryServer();
        await using var sync = new DocumentSyncFeature();
        await using var diagnostics = new DiagnosticsFeature(sync, debounce: TimeSpan.Zero);
        diagnostics.Configure(server.Client);
        server.Client.Start();
        diagnostics.OnRegistrations(Registrations("""
            {"id":"1","method":"textDocument/diagnostic","registerOptions":{"identifier":"syntax"}},
            {"id":"2","method":"textDocument/diagnostic","registerOptions":{"identifier":"HotReloadDiagnostics"}},
            {"id":"3","method":"textDocument/diagnostic","registerOptions":{"documentSelector":[{"language":"aspnetcorerazor"}]}}
            """));
        await sync.OnSessionReadyAsync(server.Client, cancellationToken);
        await diagnostics.OnSessionReadyAsync(server.Client, cancellationToken);

        // Act
        sync.Open(Uri, "csharp", "class A {}");
        await server.ReceiveAsync(cancellationToken);
        var pull = await server.ReceiveAsync(cancellationToken);
        var extra = server.ReceiveAsync(cancellationToken);
        var completed = await Task.WhenAny(extra, Task.Delay(300, cancellationToken));

        // Assert
        pull.GetProperty("params").GetProperty("identifier").GetString().ShouldBe("syntax");
        completed.ShouldNotBe(extra);
    }
}