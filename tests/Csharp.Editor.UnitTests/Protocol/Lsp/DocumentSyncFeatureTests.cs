using System.Text.Json;

using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.UnitTests.Protocol.Infrastructure;

namespace Csharp.Editor.UnitTests.Protocol.Lsp;

public sealed class DocumentSyncFeatureTests
{
    private static readonly DocumentUri Uri = DocumentUri.FromFilePath(Path.Combine(Path.GetTempPath(), "Order.cs"));

    private static TextChange Insert(int line, int character, string text) =>
        new(new TextRange(new TextPosition(line, character), new TextPosition(line, character)), text);

    [Fact(DisplayName = "Deve enviar didOpen e didChange incremental com versão, na ordem")]
    [Trait("Category", "Success")]
    public async Task OpenAndChange_WithSession_ShouldSendInOrder()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var server = new InMemoryServer();
        server.Client.Start();
        await using var sync = new DocumentSyncFeature();
        await sync.OnSessionReadyAsync(server.Client, cancellationToken);

        // Act
        sync.Open(Uri, "csharp", "class A {}");
        sync.Change(Uri, 2, [Insert(0, 8, "int x; ")]);
        sync.Save(Uri);
        sync.Close(Uri);
        await sync.FlushAsync();

        // Assert
        var open = await server.ReceiveAsync(cancellationToken);
        var change = await server.ReceiveAsync(cancellationToken);
        var save = await server.ReceiveAsync(cancellationToken);
        var close = await server.ReceiveAsync(cancellationToken);
        open.GetProperty("method").GetString().ShouldBe("textDocument/didOpen");
        open.GetProperty("params").GetProperty("textDocument").GetProperty("version").GetInt32().ShouldBe(1);
        change.GetProperty("method").GetString().ShouldBe("textDocument/didChange");
        change.GetProperty("params").GetProperty("textDocument").GetProperty("version").GetInt32().ShouldBe(2);
        var contentChange = change.GetProperty("params").GetProperty("contentChanges")[0];
        contentChange.GetProperty("range").GetProperty("start").GetProperty("character").GetInt32().ShouldBe(8);
        contentChange.GetProperty("text").GetString().ShouldBe("int x; ");
        save.GetProperty("method").GetString().ShouldBe("textDocument/didSave");
        close.GetProperty("method").GetString().ShouldBe("textDocument/didClose");
    }

    [Fact(DisplayName = "Deve manter o texto atual e reabrir os documentos quando uma sessão começar")]
    [Trait("Category", "Success")]
    public async Task SessionReady_AfterOfflineEdits_ShouldReopenWithCurrentText()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var sync = new DocumentSyncFeature();
        sync.Open(Uri, "csharp", "class A {}");
        sync.Change(Uri, 2, [Insert(0, 9, "int x; ")]);
        sync.Change(Uri, 3, [Insert(0, 0, "// novo\n")]);
        await using var server = new InMemoryServer();
        server.Client.Start();

        // Act
        await sync.OnSessionReadyAsync(server.Client, cancellationToken);

        // Assert
        var reopen = await server.ReceiveAsync(cancellationToken);
        var document = reopen.GetProperty("params").GetProperty("textDocument");
        reopen.GetProperty("method").GetString().ShouldBe("textDocument/didOpen");
        document.GetProperty("version").GetInt32().ShouldBe(3);
        document.GetProperty("text").GetString().ShouldBe("// novo\nclass A {int x; }");
    }

    [Fact(DisplayName = "Deve descartar mudança com versão que não cresce")]
    [Trait("Category", "Failed")]
    public async Task Change_StaleVersion_ShouldBeIgnored()
    {
        // Arrange
        await using var sync = new DocumentSyncFeature();
        sync.Open(Uri, "csharp", "ab");
        sync.Change(Uri, 2, [Insert(0, 2, "c")]);

        // Act
        sync.Change(Uri, 2, [Insert(0, 0, "X")]);
        var snapshot = await sync.SnapshotAsync();

        // Assert
        snapshot[Uri].ShouldBe((2, "abc"));
    }

    [Fact(DisplayName = "Não deve enviar nada sem sessão, mas deve esquecer o documento fechado")]
    [Trait("Category", "Failed")]
    public async Task Close_WithoutSession_ShouldForgetDocument()
    {
        // Arrange
        await using var sync = new DocumentSyncFeature();
        sync.Open(Uri, "csharp", "ab");

        // Act
        sync.Close(Uri);
        var snapshot = await sync.SnapshotAsync();

        // Assert
        snapshot.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve parar de enviar quando a sessão terminar")]
    [Trait("Category", "Failed")]
    public async Task SessionEnded_ThenChange_ShouldNotSend()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var server = new InMemoryServer();
        server.Client.Start();
        await using var sync = new DocumentSyncFeature();
        await sync.OnSessionReadyAsync(server.Client, cancellationToken);
        sync.Open(Uri, "csharp", "ab");
        await server.ReceiveAsync(cancellationToken);

        // Act
        sync.OnSessionEnded();
        sync.Change(Uri, 2, [Insert(0, 2, "c")]);
        sync.Save(Uri);
        await sync.FlushAsync();
        var received = server.ReceiveAsync(cancellationToken);
        var completed = await Task.WhenAny(received, Task.Delay(300, cancellationToken));

        // Assert
        completed.ShouldNotBe(received);
        (await sync.SnapshotAsync())[Uri].ShouldBe((2, "abc"));
    }
}