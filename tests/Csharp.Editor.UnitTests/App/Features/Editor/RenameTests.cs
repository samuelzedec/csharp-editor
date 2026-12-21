using System.Text;
using System.Text.Json;

using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Lsp.Language;
using Csharp.Editor.UnitTests.Fakers;
using Csharp.Editor.UnitTests.Protocol.Infrastructure;

namespace Csharp.Editor.UnitTests.App.Features.Editor;

/// <summary>Rename (Fase 1A, E6) com um servidor LSP em memória.</summary>
public sealed class RenameTests : IAsyncDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"rename-{Guid.NewGuid():N}");
    private readonly SingleThreadDispatcher _ui = new();
    private readonly InMemoryServer _server = new();
    private readonly DocumentSyncFeature _sync = new();
    private readonly LanguageFeatures _language;
    private readonly EditorWorkspaceViewModel _workspace;
    private readonly RenameViewModel _rename;

    public RenameTests()
    {
        Directory.CreateDirectory(_directory);
        _language = new LanguageFeatures(_sync);
        _workspace = new EditorWorkspaceViewModel(_sync, language: _language);
        _rename = new RenameViewModel(_workspace, new WorkspaceEditApplier(_workspace, _ui), _language);
    }

    private CancellationToken Token => TestContext.Current.CancellationToken;

    private string Write(string name, string text)
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    private async Task<EditorDocumentViewModel> OpenAsync(string path)
    {
        _server.Client.Start();
        await _sync.OnSessionReadyAsync(_server.Client, Token);
        await _language.OnSessionReadyAsync(_server.Client, Token);
        var tab = (await _workspace.OpenAsync(path))!;
        tab.Caret = new TextPosition(0, 7);
        return tab;
    }

    private async Task<JsonElement> AnswerAsync(string method, string result)
    {
        while (true)
        {
            var message = await _server.ReceiveAsync(Token);
            if (message.TryGetProperty("id", out var id) && message.GetProperty("method").GetString() == method)
            {
                await _server.SendAsync($$"""{"jsonrpc":"2.0","id":{{id.GetRawText()}},"result":{{result}}}""", Token);
                return message.GetProperty("params");
            }
        }
    }

    private async Task FailAsync(string method, string error)
    {
        while (true)
        {
            var message = await _server.ReceiveAsync(Token);
            if (message.TryGetProperty("id", out var id) && message.GetProperty("method").GetString() == method)
            {
                await _server.SendAsync($$$"""{"jsonrpc":"2.0","id":{{{id.GetRawText()}}},"error":{"code":-32603,"message":"{{{error}}}"}}""", Token);
                return;
            }
        }
    }

    private static string Edit(string uri, int line, int start, int end, string text) =>
        $$$"""{"textDocument":{"uri":"{{{uri}}}","version":null},"edits":[{"range":{"start":{"line":{{{line}}},"character":{{{start}}}},"end":{"line":{{{line}}},"character":{{{end}}}}},"newText":"{{{text}}}"}]}""";

    [Fact(DisplayName = "Deve renomear na aba aberta e no arquivo fechado com o nome digitado")]
    [Trait("Category", "Success")]
    public async Task ConfirmAsync_OpenAndClosedFiles_ShouldApplyEverywhere()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var open = Write("A.cs", "class Pedido {}");
            var closed = Write("B.cs", "class B { Pedido p; }");
            var tab = await OpenAsync(open);
            var starting = _rename.StartAsync(Token);
            await AnswerAsync("textDocument/prepareRename", """{"start":{"line":0,"character":6},"end":{"line":0,"character":12}}""");
            var session = (await starting)!;

            // Act
            session.NewName = "Order";
            var confirming = _rename.ConfirmAsync(Token);
            var parameters = await AnswerAsync("textDocument/rename", $$"""
                {"documentChanges":[{{Edit(tab.Uri.Value, 0, 6, 12, "Order")}},{{Edit(DocumentUri.FromFilePath(closed).Value, 0, 10, 16, "Order")}}]}
                """);
            var renamed = await confirming;

            // Assert
            session.Target.Placeholder.ShouldBe("Pedido");
            parameters.GetProperty("newName").GetString().ShouldBe("Order");
            renamed.ShouldBeTrue();
            _rename.IsActive.ShouldBeFalse();
            tab.Document.Text.ShouldBe("class Order {}");
            tab.IsDirty.ShouldBeTrue();
            (await File.ReadAllTextAsync(closed, Token)).ShouldBe("class B { Order p; }");
        });
    }

    [Fact(DisplayName = "Deve avisar e não abrir a caixa quando o servidor recusa o rename")]
    [Trait("Category", "Failed")]
    public async Task StartAsync_ServerRefuses_ShouldNotify()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync(Write("A.cs", "class Pedido {}"));

            // Act
            var starting = _rename.StartAsync(Token);
            await FailAsync("textDocument/prepareRename", "Não é possível renomear palavras-chave.");
            var session = await starting;

            // Assert
            session.ShouldBeNull();
            _rename.IsActive.ShouldBeFalse();
            _workspace.Notice!.ShouldContain("Não é possível renomear");
        });
    }

    [Fact(DisplayName = "Não deve pedir rename quando o nome não mudou")]
    [Trait("Category", "Failed")]
    public async Task ConfirmAsync_SameName_ShouldDoNothing()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var tab = await OpenAsync(Write("A.cs", "class Pedido {}"));
            var starting = _rename.StartAsync(Token);
            await AnswerAsync("textDocument/prepareRename", """{"range":{"start":{"line":0,"character":6},"end":{"line":0,"character":12}},"placeholder":"Pedido"}""");
            await starting;

            // Act
            var renamed = await _rename.ConfirmAsync(Token);

            // Assert
            renamed.ShouldBeFalse();
            _rename.IsActive.ShouldBeFalse();
            tab.Document.Text.ShouldBe("class Pedido {}");
        });
    }

    [Fact(DisplayName = "Deve cancelar o rename quando o documento muda com a caixa aberta")]
    [Trait("Category", "Failed")]
    public async Task Session_DocumentChanged_ShouldCancel()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var tab = await OpenAsync(Write("A.cs", "class Pedido {}"));
            var starting = _rename.StartAsync(Token);
            await AnswerAsync("textDocument/prepareRename", """{"start":{"line":0,"character":6},"end":{"line":0,"character":12}}""");
            await starting;

            // Act
            tab.Document.Insert(0, "// x\n");

            // Assert
            _rename.IsActive.ShouldBeFalse();
            (await _rename.ConfirmAsync(Token)).ShouldBeFalse();
        });
    }

    public async ValueTask DisposeAsync()
    {
        _ui.Dispose();
        await _sync.DisposeAsync();
        await _server.DisposeAsync();
        Directory.Delete(_directory, recursive: true);
    }
}