using System.Text;
using System.Text.Json;
using System.Windows.Input;

using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Lsp.Language;
using Csharp.Editor.UnitTests.Fakers;
using Csharp.Editor.UnitTests.Protocol.Infrastructure;

using NSubstitute;

namespace Csharp.Editor.UnitTests.App.Features.Editor;

/// <summary>Ações rápidas e lâmpada (Fase 1A, E6) com um servidor LSP em memória.</summary>
public sealed class QuickActionsTests : IAsyncDisposable
{
    private const string Actions = """[{"title":"using System.Text;","kind":"quickfix","data":{"id":1}},{"title":"Extrair método","kind":"refactor.extract","data":{"id":2}}]""";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"quick-actions-{Guid.NewGuid():N}");
    private readonly SingleThreadDispatcher _ui = new();
    private readonly InMemoryServer _server = new();
    private readonly DocumentSyncFeature _sync = new();
    private readonly LanguageFeatures _language;
    private readonly EditorWorkspaceViewModel _workspace;
    private readonly QuickActionsViewModel _quickActions;

    public QuickActionsTests()
    {
        Directory.CreateDirectory(_directory);
        _language = new LanguageFeatures(_sync);
        _workspace = new EditorWorkspaceViewModel(_sync, language: _language);
        _quickActions = new QuickActionsViewModel(_workspace, new WorkspaceEditApplier(_workspace, _ui), _language) { LightbulbDelay = TimeSpan.FromHours(1) };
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

    /// <summary>Responde o próximo request <paramref name="method"/> (ignora notificações e outros requests).</summary>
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

    [Fact(DisplayName = "Deve abrir o menu com correções primeiro e aplicar a ação resolvida num único desfazer")]
    [Trait("Category", "Success")]
    public async Task RequestAndApply_ShouldOpenMenuAndApplyResolvedEdit()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var (tab, path) = await OpenAsync("class A {}");
            QuickActionsMenu? shown = null;
            _quickActions.MenuRequested += menu => shown = menu;

            // Act
            var requesting = _quickActions.RequestAsync(Token);
            await AnswerAsync("textDocument/codeAction", Actions);
            var menu = (await requesting)!;
            var applying = _quickActions.ApplyAsync(menu, menu.Actions[0], Token);
            var resolveParams = await AnswerAsync("codeAction/resolve", $$$"""
                {"title":"using System.Text;","edit":{"documentChanges":[{"textDocument":{"uri":"{{{tab.Uri.Value}}}","version":null},
                 "edits":[{"range":{"start":{"line":0,"character":0},"end":{"line":0,"character":0}},"newText":"using System.Text;\n"}]}]}}
                """);
            var applied = await applying;
            var text = tab.Document.Text;
            tab.Document.UndoStack.Undo();

            // Assert
            shown.ShouldBe(menu);
            menu.Actions.Select(action => action.Title).ShouldBe(["using System.Text;", "Extrair método"]);
            resolveParams.GetProperty("data").GetProperty("id").GetInt32().ShouldBe(1);
            applied.ShouldBeTrue();
            text.ShouldBe("using System.Text;\nclass A {}");
            tab.Document.Text.ShouldBe("class A {}");
            (await File.ReadAllTextAsync(path, Token)).ShouldBe("class A {}");
        });
    }

    [Fact(DisplayName = "Deve descartar a ação quando o texto muda depois de o menu abrir")]
    [Trait("Category", "Failed")]
    public async Task ApplyAsync_TextChangedAfterMenu_ShouldDiscard()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var (tab, _) = await OpenAsync("class A {}");
            var requesting = _quickActions.RequestAsync(Token);
            await AnswerAsync("textDocument/codeAction", Actions);
            var menu = (await requesting)!;

            // Act
            tab.Document.Insert(0, "// x\n");
            var applied = await _quickActions.ApplyAsync(menu, menu.Actions[0], Token);

            // Assert
            applied.ShouldBeFalse();
            tab.Document.Text.ShouldBe("// x\nclass A {}");
        });
    }

    [Fact(DisplayName = "Deve abrir o menu com os comandos de outras features mesmo sem ação do servidor")]
    [Trait("Category", "Success")]
    public async Task RequestAsync_QuickCommandsOnly_ShouldOpenMenu()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var (tab, _) = await OpenAsync("class A {}");
            var command = Substitute.For<ICommand>();
            _workspace.QuickCommands = document => Task.FromResult<IReadOnlyList<QuickCommand>>(ReferenceEquals(document, tab) ? [new QuickCommand("Ver o plano do SQL", command)] : []);

            // Act
            var requesting = _quickActions.RequestAsync(Token);
            await AnswerAsync("textDocument/codeAction", "[]");
            var menu = await requesting;

            // Assert
            menu.ShouldNotBeNull();
            menu.Actions.ShouldBeEmpty();
            menu.Commands.ShouldHaveSingleItem().Title.ShouldBe("Ver o plano do SQL");
        });
    }

    [Fact(DisplayName = "Deve avisar quando não há ação na posição e não abrir menu")]
    [Trait("Category", "Failed")]
    public async Task RequestAsync_NoActions_ShouldNotify()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync("class A {}");
            var opened = false;
            _quickActions.MenuRequested += _ => opened = true;

            // Act
            var requesting = _quickActions.RequestAsync(Token);
            await AnswerAsync("textDocument/codeAction", "[]");
            var menu = await requesting;

            // Assert
            menu.ShouldBeNull();
            opened.ShouldBeFalse();
            _workspace.Notice.ShouldBe("Nenhuma ação rápida disponível aqui.");
        });
    }

    [Fact(DisplayName = "Deve abrir o menu só com a correção pelo Claude quando o Roslyn não tem ação para o erro")]
    [Trait("Category", "Success")]
    public async Task RequestAsync_ErrorWithoutActions_ShouldOfferClaude()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var (tab, path) = await OpenAsync("class A {}");
            var problem = new EditorDiagnostic(DocumentUri.FromFilePath(path), new TextRange(new TextPosition(0, 0), new TextPosition(0, 5)), DiagnosticSeverity.Error, "erro");
            tab.Diagnostics = [problem];
            var fix = Substitute.For<ICommand>();
            fix.CanExecute(problem).Returns(true);
            _workspace.FixProblem = fix;

            // Act
            var requesting = _quickActions.RequestAsync(Token);
            await AnswerAsync("textDocument/codeAction", "[]");
            var menu = (await requesting)!;
            _quickActions.FixProblem(menu);

            // Assert
            menu.Actions.ShouldBeEmpty();
            menu.Problem.ShouldBe(problem);
            fix.Received(1).Execute(problem);
        });
    }

    [Fact(DisplayName = "Deve mostrar a lâmpada na linha do cursor depois do debounce e apagar ao mudar de linha")]
    [Trait("Category", "Success")]
    public async Task Lightbulb_CaretStops_ShouldShowThenClearOnLineChange()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            _quickActions.LightbulbDelay = TimeSpan.FromMilliseconds(50);
            var (tab, _) = await OpenAsync("class A {}\nclass B {}");
            tab.Caret = new TextPosition(1, 3);
            var beforeDebounce = _quickActions.LightbulbLine;

            // Act
            var answering = AnswerUntilLineAsync(1);
            await _quickActions.LightbulbRefresh;
            await answering;
            var shown = (_quickActions.LightbulbLine, _quickActions.LightbulbIsFix);
            tab.Caret = new TextPosition(0, 0);

            // Assert
            beforeDebounce.ShouldBeNull();
            shown.ShouldBe((1, false));
            _quickActions.LightbulbLine.ShouldBeNull();
        });
    }

    /// <summary>Responde os pedidos da lâmpada; o da linha esperada recebe ações, os outros nenhuma.</summary>
    private async Task AnswerUntilLineAsync(int line)
    {
        while (true)
        {
            var message = await _server.ReceiveAsync(Token);
            if (!message.TryGetProperty("id", out var id) || message.GetProperty("method").GetString() != "textDocument/codeAction")
                continue;

            var requested = message.GetProperty("params").GetProperty("range").GetProperty("start").GetProperty("line").GetInt32();
            await _server.SendAsync($$"""{"jsonrpc":"2.0","id":{{id.GetRawText()}},"result":{{(requested == line ? Actions : "[]")}}}""", Token);
            if (requested == line)
                return;
        }
    }

    public async ValueTask DisposeAsync()
    {
        _ui.Dispose();
        await _sync.DisposeAsync();
        await _server.DisposeAsync();
        Directory.Delete(_directory, recursive: true);
    }
}