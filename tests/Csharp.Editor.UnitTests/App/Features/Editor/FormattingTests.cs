using System.Text;
using System.Text.Json;

using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.App.Features.Settings;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Lsp.Language;
using Csharp.Editor.UnitTests.Fakers;
using Csharp.Editor.UnitTests.Protocol.Infrastructure;

namespace Csharp.Editor.UnitTests.App.Features.Editor;

/// <summary>Formatar pelo servidor (Fase 1A, E5) com um servidor LSP em memória.</summary>
public sealed class FormattingTests : IAsyncDisposable
{
    private const string Edit = """{"range":{"start":{"line":0,"character":7},"end":{"line":0,"character":7}},"newText":" "}""";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"formatting-{Guid.NewGuid():N}");
    private readonly SingleThreadDispatcher _ui = new();
    private readonly InMemoryServer _server = new();
    private readonly DocumentSyncFeature _sync = new();
    private readonly LanguageFeatures _language;
    private readonly EditorWorkspaceViewModel _workspace;

    public FormattingTests()
    {
        Directory.CreateDirectory(_directory);
        _language = new LanguageFeatures(_sync);
        _workspace = new EditorWorkspaceViewModel(_sync, language: _language);
    }

    private CancellationToken Token => TestContext.Current.CancellationToken;

    private async Task<(EditorDocumentViewModel Tab, string Path)> OpenAsync(string text)
    {
        _server.Client.Start();
        await _sync.OnSessionReadyAsync(_server.Client, Token);
        await _language.OnSessionReadyAsync(_server.Client, Token);
        var path = Path.Combine(_directory, "A.cs");
        await File.WriteAllTextAsync(path, text, new UTF8Encoding(false), Token);
        return ((await _workspace.OpenAsync(path))!, path);
    }

    /// <summary>Lê mensagens até chegar o request de formatação; devolve o id (JSON bruto) e os params.</summary>
    private async Task<(string Id, string Method, JsonElement Params)> ReceiveFormattingAsync()
    {
        while (true)
        {
            var message = await _server.ReceiveAsync(Token);
            if (message.TryGetProperty("id", out var id) && message.GetProperty("method").GetString() is { } method && method.Contains("ormatting", StringComparison.Ordinal))
                return (id.GetRawText(), method, message.GetProperty("params"));
        }
    }

    private ValueTask ReplyAsync(string id, string result) =>
        _server.SendAsync($$"""{"jsonrpc":"2.0","id":{{id}},"result":{{result}}}""", Token);

    [Fact(DisplayName = "Deve formatar o documento com as opções de recuo da aba, num único desfazer")]
    [Trait("Category", "Success")]
    public async Task FormatAsync_Document_ShouldApplyEditsWithSingleUndo()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var (tab, _) = await OpenAsync("class A{}");

            // Act
            var formatting = _workspace.FormatAsync(tab, cancellationToken: Token);
            var (id, method, parameters) = await ReceiveFormattingAsync();
            await ReplyAsync(id, $"[{Edit}]");
            var outcome = await formatting;
            var formatted = tab.Document.Text;
            tab.Document.UndoStack.Undo();

            // Assert
            outcome.ShouldBe(FormatOutcome.Formatted);
            method.ShouldBe("textDocument/formatting");
            parameters.GetProperty("options").GetProperty("tabSize").GetInt32().ShouldBe(tab.Indentation.Size);
            formatted.ShouldBe("class A {}");
            tab.Document.Text.ShouldBe("class A{}");
        });
    }

    [Fact(DisplayName = "Deve formatar só a seleção com rangeFormatting")]
    [Trait("Category", "Success")]
    public async Task FormatAsync_Range_ShouldSendRangeFormatting()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var (tab, _) = await OpenAsync("class A{}");
            var range = new TextRange(new TextPosition(0, 0), new TextPosition(0, 9));

            // Act
            var formatting = _workspace.FormatAsync(tab, range, Token);
            var (id, method, parameters) = await ReceiveFormattingAsync();
            await ReplyAsync(id, "[]");
            await formatting;

            // Assert
            method.ShouldBe("textDocument/rangeFormatting");
            parameters.GetProperty("range").GetProperty("end").GetProperty("character").GetInt32().ShouldBe(9);
        });
    }

    [Fact(DisplayName = "Deve descartar a formatação quando o texto muda antes da resposta")]
    [Trait("Category", "Failed")]
    public async Task FormatAsync_TextChangedMeanwhile_ShouldDiscard()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var (tab, _) = await OpenAsync("class A{}");

            // Act
            var formatting = _workspace.FormatAsync(tab, cancellationToken: Token);
            var (id, _, _) = await ReceiveFormattingAsync();
            tab.Document.Insert(0, "// x\n");
            await ReplyAsync(id, $"[{Edit}]");
            var outcome = await formatting;

            // Assert
            outcome.ShouldBe(FormatOutcome.Discarded);
            tab.Document.Text.ShouldBe("// x\nclass A{}");
        });
    }

    [Fact(DisplayName = "Deve salvar sem formatar e avisar quando o servidor não responde a tempo")]
    [Trait("Category", "Failed")]
    public async Task SaveAsync_FormatOnSaveTimeout_ShouldSaveAnyway()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var (tab, path) = await OpenAsync("class A{}");
            await _workspace.ApplySettingsAsync(UserSettings.Default with { FormatOnSave = true });
            _workspace.FormatOnSaveTimeout = TimeSpan.FromMilliseconds(100);
            tab.Document.Insert(9, "\n");

            // Act
            var saved = await _workspace.SaveAsync(tab);

            // Assert
            saved.ShouldBeTrue();
            (await File.ReadAllTextAsync(path, Token)).ShouldBe("class A{}\n");
            _workspace.Notice!.ShouldContain("sem formatar");
            tab.IsDirty.ShouldBeFalse();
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