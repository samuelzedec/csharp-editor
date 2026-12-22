using System.Text;

using Csharp.Editor.App.Features.Claude;
using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Core.Agent;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Agent;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.UnitTests.App.Features.Shell;
using Csharp.Editor.UnitTests.Fakers;

using NSubstitute;

namespace Csharp.Editor.UnitTests.App.Features.Claude;

/// <summary>Painel e revisão de edições com o editor de verdade, arquivos em disco e um agente falso.</summary>
public sealed class ClaudePanelTests : IAsyncDisposable
{
    private const string Original = "class Order\n{\n    void Place() { }\n}\n";

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"claude-panel-{Guid.NewGuid():N}");
    private readonly SingleThreadDispatcher _ui = new();
    private readonly DocumentSyncFeature _sync = new();
    private readonly IAgentSession _session = Substitute.For<IAgentSession>();
    private readonly FakeAgentSessions _sessions;
    private readonly FakeAgentAccounts _accounts = new() { Accounts = { FakeAgentAccounts.Personal, FakeAgentAccounts.Work } };
    private readonly ShellHarness.InMemoryClaudeStore _store = new();
    private readonly EditorWorkspaceViewModel _editor;
    private readonly ClaudePanelViewModel _panel;
    private readonly string _file;

    public ClaudePanelTests()
    {
        Directory.CreateDirectory(_root);
        _file = Path.Combine(_root, "Order.cs");
        File.WriteAllText(_file, Original);
        _session.StartAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Result.Success());
        _session.SendAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Result.Success());
        _editor = new EditorWorkspaceViewModel(_sync);
        _sessions = new FakeAgentSessions(_session);
        _panel = new ClaudePanelViewModel(_sessions, _accounts, _editor, _ui, _store);
    }

    private CancellationToken Token => TestContext.Current.CancellationToken;

    private async Task OpenAsync(bool isTrusted = true)
    {
        _store.Saved = _store.Saved with { IsTrusted = isTrusted };
        await _panel.OpenSolutionAsync(_root, "Amostra");
    }

    private Task SendAsync(string text)
    {
        _panel.Active!.Input = text;
        return _panel.SendAsync();
    }

    /// <summary>Entrega o evento como a sessão faz e deixa a UI processá-lo.</summary>
    private async Task RaiseAsync(params AgentEvent[] events)
    {
        foreach (var received in events)
            _session.EventReceived += Raise.Event<Action<AgentEvent>>(received);

        await Task.Yield();
    }

    private async Task UntilAsync(Func<bool> condition)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Token);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition())
            await Task.Delay(5, limit.Token);
    }

    private AgentEditRequest Edit(string oldText = "Place", string newText = "Submit", string? path = null) =>
        new("t1", "Edit", path ?? _file, oldText, newText, false);

    [Fact(DisplayName = "Deve iniciar o Claude só no primeiro envio e mandar o arquivo aberto como contexto")]
    [Trait("Category", "Success")]
    public async Task SendAsync_TwoMessages_ShouldStartOnceWithContext()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            await _editor.OpenAsync(_file);

            // Act
            await SendAsync("primeira");
            await RaiseAsync(new AgentTurnFinished(AgentTurnOutcome.Completed, null));
            await SendAsync("segunda");

            // Assert
            await _session.Received(1).StartAsync(_root, null, Arg.Any<CancellationToken>());
            await _session.Received(1).SendAsync(Arg.Is<string>(message => message.StartsWith("primeira") && message.Contains("Arquivo aberto no editor: Order.cs")), Arg.Any<CancellationToken>());
            await _session.Received(1).SendAsync(Arg.Is<string>(message => message.StartsWith("segunda")), Arg.Any<CancellationToken>());
            _panel.Active!.Input.ShouldBeEmpty();
        });
    }

    [Fact(DisplayName = "Deve mandar o trecho selecionado, e nada do editor quando a etiqueta é removida")]
    [Trait("Category", "Success")]
    public async Task SendAsync_Selection_ShouldFollowContextChips()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            var tab = (await _editor.OpenAsync(_file))!;
            tab.Selection = new TextRange(new TextPosition(2, 4), new TextPosition(2, 16));

            // Act
            var chip = _panel.SelectionContext;
            await SendAsync("com");
            await RaiseAsync(new AgentTurnFinished(AgentTurnOutcome.Completed, null));
            _panel.RemoveSelectionContextCommand.Execute(null);
            _panel.RemoveFileContextCommand.Execute(null);
            await SendAsync("sem");

            // Assert
            chip.ShouldBe("Order.cs:3");
            await _session.Received(1).SendAsync(Arg.Is<string>(message => message.StartsWith("com") && message.Contains("void Place()")), Arg.Any<CancellationToken>());
            await _session.Received(1).SendAsync("sem", Arg.Any<CancellationToken>());
        });
    }

    [Fact(DisplayName = "Não deve iniciar o Claude antes de a pasta ser confiável, e deve lembrar da confiança")]
    [Trait("Category", "Failed")]
    public async Task SendAsync_UntrustedFolder_ShouldNotStart()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync(isTrusted: false);

            // Act
            await SendAsync("oi");
            var needed = _panel.NeedsTrust;
            await _panel.TrustCommand.ExecuteAsync(null);

            // Assert
            await _session.DidNotReceive().StartAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
            needed.ShouldBeTrue();
            _panel.IsReady.ShouldBeTrue();
            _store.Saved.IsTrusted.ShouldBeTrue();
        });
    }

    [Fact(DisplayName = "Deve devolver o texto à caixa com o motivo quando o Claude não inicia")]
    [Trait("Category", "Failed")]
    public async Task SendAsync_StartFails_ShouldReturnText()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            _session.StartAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Error.Unavailable("Claude Code não encontrado.", "X"));

            // Act
            await SendAsync("oi");

            // Assert
            (_panel.Active!.Input, _panel.Active!.Problem, _panel.Active!.IsRunning).ShouldBe(("oi", "Claude Code não encontrado.", false));
            _panel.Active!.Items.ShouldBeEmpty();
        });
    }

    [Theory(DisplayName = "Deve oferecer abrir no terminal só quando o Claude Code não está conectado a uma conta")]
    [Trait("Category", "Failed")]
    [InlineData(ClaudeCodes.NotLoggedIn, true)]
    [InlineData(ClaudeCodes.NotFound, false)]
    public async Task SendAsync_StartFails_ShouldOfferTerminalOnlyForLogin(string code, bool expected)
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            _session.StartAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Error.Unavailable("Falhou.", code));

            // Act
            await SendAsync("oi");
            var needsLogin = _panel.Active!.NeedsLogin;
            _session.StartAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Result.Success());
            await SendAsync("de novo");

            // Assert
            needsLogin.ShouldBe(expected);
            _panel.Active!.NeedsLogin.ShouldBeFalse();
        });
    }

    [Fact(DisplayName = "Deve juntar o texto num só bloco acima da mensagem na fila, e enviá-la quando o turno acaba")]
    [Trait("Category", "Success")]
    public async Task SendAsync_WhileRunning_ShouldQueueBelowAnswer()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            await SendAsync("primeira");
            await RaiseAsync(new AgentTextDelta("Ol"));

            // Act
            await SendAsync("segunda");
            await RaiseAsync(new AgentTextDelta("á"), new AgentTextDelta("!"));
            var queued = _panel.Active!.Items.ToList();
            var wasQueued = ((UserMessageItem)queued[^1]).IsQueued;
            await RaiseAsync(new AgentTurnFinished(AgentTurnOutcome.Completed, null));

            // Assert
            queued.Count.ShouldBe(3);
            queued[1].ShouldBeOfType<AssistantMessageItem>().Text.ShouldBe("Olá!");
            wasQueued.ShouldBeTrue();
            ((UserMessageItem)queued[^1]).IsQueued.ShouldBeFalse();
            await _session.Received(1).SendAsync("segunda", Arg.Any<CancellationToken>());
        });
    }

    [Fact(DisplayName = "Deve devolver à caixa o que estava na fila quando o processo cai")]
    [Trait("Category", "Failed")]
    public async Task ProcessExited_WithQueue_ShouldReturnQueuedText()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            await SendAsync("primeira");
            await SendAsync("segunda");
            await SendAsync("terceira");

            // Act
            await RaiseAsync(new AgentProcessExited(1, "faltou memória"));

            // Assert
            _panel.Active!.Input.ShouldBe("segunda\n\nterceira");
            _panel.Active!.Problem.ShouldBe("O Claude Code parou: faltou memória");
            _panel.Active!.IsRunning.ShouldBeFalse();
            _panel.Active!.Items.OfType<UserMessageItem>().ShouldHaveSingleItem();
        });
    }

    [Fact(DisplayName = "Não deve enviar a mensagem se a aba foi fechada enquanto o Claude iniciava")]
    [Trait("Category", "Failed")]
    public async Task CloseActiveTabAsync_WhileStarting_ShouldDropOldMessage()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            var starting = new TaskCompletionSource<Result>();
            _session.StartAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(starting.Task);
            var sending = SendAsync("antiga");

            // Act
            await _panel.CloseActiveTabAsync();
            starting.SetResult(Result.Success());
            await sending;

            // Assert
            await _session.DidNotReceive().SendAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
            _panel.Active!.Items.ShouldBeEmpty();
            _panel.Active!.IsRunning.ShouldBeFalse();
        });
    }

    [Fact(DisplayName = "Deve mostrar o diff sem tocar no buffer e, aceito, trazer o disco num único desfazer")]
    [Trait("Category", "Success")]
    public async Task DecideAsync_EditAccepted_ShouldApplyDiskTextWithSingleUndo()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            await SendAsync("renomeie");
            var deciding = _panel.Active!.DecideAsync(Edit(), Token);
            await UntilAsync(() => _panel.Reviews.Current is not null);
            var tab = _editor.ActiveTab!;
            var (review, buffer) = (tab.Review!, tab.Document.Text);

            // Act
            _panel.Reviews.Accept();
            var decision = await deciding;
            var stillShown = tab.Review == review;
            await File.WriteAllTextAsync(_file, Original.Replace("Place", "Submit"), Token);
            await _panel.Reviews.FinishAsync("t1");
            var (text, isDirty, shown) = (tab.Document.Text, tab.IsDirty, tab.Review);
            tab.Document.UndoStack.Undo();

            // Assert
            (review.AddedText, review.RemovedText, buffer).ShouldBe(("+1", "−1", Original));
            decision.ShouldBe(AgentPermissionDecision.Allowed);
            stillShown.ShouldBeTrue();
            (text, isDirty, shown).ShouldBe((Original.Replace("Place", "Submit"), false, null));
            tab.Document.Text.ShouldBe(Original);
        });
    }

    [Fact(DisplayName = "Deve recusar levando o comentário ao Claude e marcar a ação como recusada, não como falha")]
    [Trait("Category", "Failed")]
    public async Task DecideAsync_EditRejectedWithComment_ShouldDenyWithComment()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            await SendAsync("renomeie");
            await RaiseAsync(new AgentToolStarted(new AgentToolCall("t1", "Edit", null, _file, null)));
            var deciding = _panel.Active!.DecideAsync(Edit(), Token);
            await UntilAsync(() => _panel.Reviews.Current is not null);

            // Act
            _panel.Reviews.ToggleComment();
            _panel.Reviews.Current!.Comment = "use Confirm";
            _panel.Reviews.Reject();
            var decision = await deciding;
            await RaiseAsync(new AgentToolFinished("t1", true, "recusado"));

            // Assert
            decision.ShouldBeOfType<AgentPermissionDecision.Deny>().Reason.ShouldEndWith("use Confirm");
            _panel.Active!.Items.OfType<ToolItem>().ShouldHaveSingleItem().State.ShouldBe(ToolState.Refused);
            _editor.ActiveTab!.Review.ShouldBeNull();
            _editor.ActiveTab.Document.Text.ShouldBe(Original);
        });
    }

    [Fact(DisplayName = "Deve recusar a edição quando a aba em revisão é fechada")]
    [Trait("Category", "Failed")]
    public async Task DecideAsync_TabClosed_ShouldDeny()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            var deciding = _panel.Active!.DecideAsync(Edit(), Token);
            await UntilAsync(() => _panel.Reviews.Current is not null);

            // Act
            _editor.CloseWithoutPrompt(_editor.ActiveTab!);

            // Assert
            (await deciding).ShouldBeOfType<AgentPermissionDecision.Deny>();
            _panel.Reviews.Current.ShouldBeNull();
        });
    }

    [Fact(DisplayName = "Deve mostrar uma edição por vez, contando as que esperam")]
    [Trait("Category", "Success")]
    public async Task DecideAsync_TwoEdits_ShouldReviewOneAtATime()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            var first = _panel.Active!.DecideAsync(Edit(), Token);
            await UntilAsync(() => _panel.Reviews.Current is not null);
            var second = _panel.Active!.DecideAsync(Edit(newText: "Confirm") with { ToolUseId = "t2" }, Token);
            await UntilAsync(() => _panel.Reviews.Current!.Waiting == 1);

            // Act
            _panel.Reviews.Reject();
            var firstDecision = await first;
            await UntilAsync(() => _panel.Reviews.Current is not null);
            var waiting = _panel.Reviews.Current!.WaitingText;
            _panel.Reviews.Accept();

            // Assert
            firstDecision.ShouldBeOfType<AgentPermissionDecision.Deny>();
            waiting.ShouldBeNull();
            (await second).ShouldBe(AgentPermissionDecision.Allowed);
        });
    }

    [Fact(DisplayName = "Deve mostrar o arquivo novo numa aba provisória e voltar à anterior se for recusado")]
    [Trait("Category", "Failed")]
    public async Task DecideAsync_NewFileRejected_ShouldRestorePreviousTab()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            var previous = await _editor.OpenAsync(_file);
            var deciding = _panel.Active!.DecideAsync(new AgentWriteRequest("t1", "Write", Path.Combine(_root, "Novo.cs"), "class Novo;\n"), Token);
            await UntilAsync(() => _panel.Reviews.Current is not null);
            var shown = _editor.ActiveTab!;

            // Act
            _panel.Reviews.Reject();
            await deciding;

            // Assert
            (shown.Title, shown.IsProvisional, shown.Review?.IsNewFile).ShouldBe(("Novo.cs", true, null));
            _editor.Tabs.ShouldBe([previous!]);
            _editor.ActiveTab.ShouldBe(previous);
        });
    }

    [Fact(DisplayName = "Deve trocar a aba provisória pelo arquivo de verdade quando o Claude o cria")]
    [Trait("Category", "Success")]
    public async Task DecideAsync_NewFileAccepted_ShouldOpenCreatedFile()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            var path = Path.Combine(_root, "Novo.cs");
            var deciding = _panel.Active!.DecideAsync(new AgentWriteRequest("t1", "Write", path, "class Novo;\n"), Token);
            await UntilAsync(() => _panel.Reviews.Current is not null);

            // Act
            _panel.Reviews.Accept();
            await deciding;
            await File.WriteAllTextAsync(path, "class Novo;\n", Token);
            await _panel.Reviews.FinishAsync("t1");

            // Assert
            var tab = _editor.Tabs.ShouldHaveSingleItem();
            (tab.IsProvisional, tab.Document.Text, _editor.ActiveTab == tab).ShouldBe((false, "class Novo;\n", true));
        });
    }

    [Fact(DisplayName = "Deve liberar a edição sem diff quando a aprovação automática está ligada")]
    [Trait("Category", "Success")]
    public async Task DecideAsync_AutoApprove_ShouldAllowInsideSolution()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            _panel.Active!.AutoApproveEdits = true;

            // Act
            var decision = await _panel.Active!.DecideAsync(Edit(), Token);

            // Assert
            decision.ShouldBe(AgentPermissionDecision.Allowed);
            _editor.Tabs.ShouldBeEmpty();
        });
    }

    [Theory(DisplayName = "Deve pedir revisão, mesmo com aprovação automática, fora da solução e em pastas de configuração")]
    [Trait("Category", "Failed")]
    [InlineData("../fora.txt")]
    [InlineData(".claude/settings.json")]
    [InlineData(".git/hooks/pre-commit")]
    [InlineData(".mcp.json")]
    public async Task DecideAsync_AutoApproveSensitivePath_ShouldStillReview(string path)
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            _panel.Active!.AutoApproveEdits = true;

            // Act
            var deciding = _panel.Active!.DecideAsync(new AgentWriteRequest("t1", "Write", Path.Combine(_root, path), "x"), Token);
            await UntilAsync(() => _panel.Reviews.Current is not null);
            _panel.Reviews.Reject();

            // Assert
            (await deciding).ShouldBeOfType<AgentPermissionDecision.Deny>();
        });
    }

    [Fact(DisplayName = "Deve lembrar do comando liberado na conversa, só com o mesmo texto e até a próxima conversa")]
    [Trait("Category", "Success")]
    public async Task DecideAsync_CommandAllowedForSession_ShouldNotAskSameCommandAgain()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            var build = new AgentCommandRequest("t1", "Bash", "dotnet build", null);
            var first = _panel.Active!.DecideAsync(build, Token);
            await UntilAsync(() => _panel.Active!.Items.Count == 1);
            ((ActionApprovalItem)_panel.Active!.Items[0]).AllowForSessionCommand.Execute(null);

            // Act
            var decisions = (await first, await _panel.Active!.DecideAsync(build, Token));
            var other = _panel.Active!.DecideAsync(build with { Command = "dotnet build && rm x" }, Token);
            await UntilAsync(() => _panel.Active!.Items.Count == 2);
            var askedOther = !other.IsCompleted;
            await _panel.NewSessionAsync();
            var again = _panel.Active!.DecideAsync(build, Token);
            await UntilAsync(() => _panel.Active!.Items.Count == 1);

            // Assert
            decisions.ShouldBe((AgentPermissionDecision.Allowed, AgentPermissionDecision.Allowed));
            askedOther.ShouldBeTrue();
            again.IsCompleted.ShouldBeFalse();
        });
    }

    [Fact(DisplayName = "Deve recusar sem cartão a consulta a uma conexão que não mostra dados ao Claude")]
    [Trait("Category", "Failed")]
    public async Task DecideAsync_QueryRefusedByConnection_ShouldDenyWithoutCard()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            _panel.DatabaseQueries = name => new DatabaseQueryCheck(name, "só estrutura");

            // Act
            var decision = await _panel.Active!.DecideAsync(new AgentQueryRequest("t1", "mcp__csharp-editor__db_query", "Loja", "select 1"), Token);

            // Assert
            decision.ShouldBe(new AgentPermissionDecision.Deny("só estrutura"));
            _panel.Active!.Items.ShouldBeEmpty();
        });
    }

    [Fact(DisplayName = "Deve mostrar o SQL no cartão e liberar as próximas consultas da mesma conexão na conversa")]
    [Trait("Category", "Success")]
    public async Task DecideAsync_QueryAllowedForSession_ShouldNotAskSameConnectionAgain()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            _panel.DatabaseQueries = name => new DatabaseQueryCheck(name, null);
            var query = new AgentQueryRequest("t1", "mcp__csharp-editor__db_query", "Loja", "select * from cliente");
            var first = _panel.Active!.DecideAsync(query, Token);
            await UntilAsync(() => _panel.Active!.Items.Count == 1);
            var card = (ActionApprovalItem)_panel.Active!.Items[0];
            card.AllowForSessionCommand.Execute(null);

            // Act
            var decisions = (await first, await _panel.Active!.DecideAsync(query with { Sql = "select * from pedido" }, Token));
            var other = _panel.Active!.DecideAsync(query with { Connection = "Produção" }, Token);
            await UntilAsync(() => _panel.Active!.Items.Count == 2);

            // Assert
            card.Title.ShouldBe("Consultar Loja?");
            card.Content.ShouldBe("select * from cliente");
            decisions.ShouldBe((AgentPermissionDecision.Allowed, AgentPermissionDecision.Allowed));
            other.IsCompleted.ShouldBeFalse();
        });
    }

    [Fact(DisplayName = "Deve mandar a conexão ativa como contexto, e não mandar quando a etiqueta é removida")]
    [Trait("Category", "Success")]
    public async Task SendAsync_DatabaseContext_ShouldFollowChip()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            _panel.ShowDatabase("Loja", "Conexão de banco ativa na IDE: \"Loja\".");

            // Act
            await SendAsync("com");
            await RaiseAsync(new AgentTurnFinished(AgentTurnOutcome.Completed, null));
            _panel.RemoveDatabaseContextCommand.Execute(null);
            await SendAsync("sem");

            // Assert
            await _session.Received(1).SendAsync(Arg.Is<string>(message => message.StartsWith("com") && message.Contains("Conexão de banco ativa na IDE: \"Loja\".")), Arg.Any<CancellationToken>());
            await _session.Received(1).SendAsync("sem", Arg.Any<CancellationToken>());
        });
    }

    [Fact(DisplayName = "Deve responder às perguntas do Claude com opções e com texto livre")]
    [Trait("Category", "Success")]
    public async Task DecideAsync_Questions_ShouldReturnAnswers()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            AgentQuestionOption[] options = [new("A", null), new("B", null)];
            var deciding = _panel.Active!.DecideAsync(new AgentQuestionRequest("t1", "AskUserQuestion", [new("Quais?", null, options, true), new("Nome?", null, options, false)]), Token);
            await UntilAsync(() => _panel.Active!.Items.Count == 1);
            var item = (QuestionsItem)_panel.Active!.Items[0];

            // Act
            var canSubmitEmpty = item.SubmitCommand.CanExecute(null);
            item.Questions[0].Options[0].Select.Execute(null);
            item.Questions[0].Options[1].Select.Execute(null);
            item.Questions[1].Other = "Outro";
            item.SubmitCommand.Execute(null);

            // Assert
            canSubmitEmpty.ShouldBeFalse();
            (await deciding).ShouldBeOfType<AgentPermissionDecision.Answer>().Answers.ShouldBe(new Dictionary<string, string> { ["Quais?"] = "A, B", ["Nome?"] = "Outro" });
        });
    }

    [Fact(DisplayName = "Deve encerrar o cartão quando o Claude para de esperar")]
    [Trait("Category", "Failed")]
    public async Task DecideAsync_Cancelled_ShouldResolveCard()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            using var waiting = new CancellationTokenSource();
            var deciding = _panel.Active!.DecideAsync(new AgentCommandRequest("t1", "Bash", "ls", null), waiting.Token);
            await UntilAsync(() => _panel.Active!.Items.Count == 1);

            // Act
            await waiting.CancelAsync();

            // Assert
            await Should.ThrowAsync<OperationCanceledException>(() => deciding);
            ((DecisionItem)_panel.Active!.Items[0]).Outcome.ShouldBe("Cancelado");
        });
    }

    [Fact(DisplayName = "Deve reabrir a solução com a última conversa e retomá-la no próximo envio")]
    [Trait("Category", "Success")]
    public async Task OpenSolutionAsync_SavedConversation_ShouldResume()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            await SendAsync("pergunta");
            await RaiseAsync(new AgentSessionStarted("s1", "claude-opus-5-5", false, "2.1"), new AgentTextCompleted("resposta"), new AgentTurnFinished(AgentTurnOutcome.Completed, null));
            await _panel.CloseSolutionAsync();
            var closed = _panel.Tabs.Count;

            // Act
            await _panel.OpenSolutionAsync(_root, "Amostra");
            var texts = (((UserMessageItem)_panel.Active!.Items[0]).Text, ((AssistantMessageItem)_panel.Active!.Items[1]).Text);
            await SendAsync("continua");

            // Assert
            closed.ShouldBe(0);
            texts.ShouldBe(("pergunta", "resposta"));
            await _session.Received(1).StartAsync(_root, "s1", Arg.Any<CancellationToken>());
        });
    }

    [Fact(DisplayName = "Deve avisar uma vez quando a conversa usa chave de API em vez da assinatura")]
    [Trait("Category", "Success")]
    public async Task SessionStarted_WithApiKey_ShouldWarnOnce()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            await SendAsync("oi");
            var started = new AgentSessionStarted("s1", "claude-opus-5-5", true, "2.1");

            // Act
            await RaiseAsync(started, started);

            // Assert
            _panel.Active!.Items.OfType<NoticeItem>().ShouldHaveSingleItem().Text.ShouldContain("ANTHROPIC_API_KEY");
        });
    }

    [Theory(DisplayName = "Deve mostrar o nome curto do modelo")]
    [Trait("Category", "Success")]
    [InlineData("claude-opus-5-5", "Opus 5.5")]
    [InlineData("claude-haiku-5-5-20260801", "Haiku 5.5")]
    [InlineData("claude-sonnet-5[1m]", "Sonnet 5")]
    [InlineData("outro", "outro")]
    public void ModelName_Id_ShouldBeReadable(string id, string expected) =>
        // Act & Assert
        ClaudeConversationViewModel.ModelName(id).ShouldBe(expected);

    public async ValueTask DisposeAsync()
    {
        _ui.Dispose();
        await _sync.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }

    [Fact(DisplayName = "Deve abrir a conversa na conta guardada da solução")]
    [Trait("Category", "Success")]
    public async Task OpenSolutionAsync_StoredAccount_ShouldStartWithIt()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            _store.Saved = _store.Saved with { Account = FakeAgentAccounts.Work.Command };
            await OpenAsync();

            // Act
            await SendAsync("oi");

            // Assert
            _panel.HasAccountChoice.ShouldBeTrue();
            _panel.Account!.Title.ShouldBe("Empresa");
            _panel.Accounts.Single(account => account.IsSelected).Command.ShouldBe(FakeAgentAccounts.Work.Command);
            _sessions.Created.ShouldHaveSingleItem().Command.ShouldBe(FakeAgentAccounts.Work.Command);
        });
    }

    [Fact(DisplayName = "Deve escolher a primeira conta conectada quando a guardada não existe mais")]
    [Trait("Category", "Success")]
    public async Task OpenSolutionAsync_MissingAccount_ShouldPickFirstLoggedIn()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            _accounts.Accounts.Insert(0, new AgentAccount("/bin/claude-antiga", IsLoggedIn: false, null, null, null));
            _store.Saved = _store.Saved with { Account = "/bin/claude-removida" };

            // Act
            await OpenAsync();

            // Assert
            _panel.Account!.Command.ShouldBe(FakeAgentAccounts.Personal.Command);
        });
    }

    [Fact(DisplayName = "Deve abrir outra aba ao trocar de conta numa conversa já começada")]
    [Trait("Category", "Success")]
    public async Task SelectAccount_ConversationStarted_ShouldOpenNewTab()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();
            await SendAsync("primeira");
            await RaiseAsync(new AgentSessionStarted("s1", "claude-opus-5-5", false, "2.1"), new AgentTurnFinished(AgentTurnOutcome.Completed, null));

            // Act
            await _panel.SelectAccountCommand.ExecuteAsync(_panel.Accounts[1]);
            await SendAsync("segunda");

            // Assert
            _panel.Tabs.Count.ShouldBe(2);
            _panel.Tabs[0].Items.OfType<UserMessageItem>().ShouldHaveSingleItem().Text.ShouldBe("primeira");
            _panel.Active!.Items.OfType<UserMessageItem>().ShouldHaveSingleItem().Text.ShouldBe("segunda");
            _panel.Account!.Command.ShouldBe(FakeAgentAccounts.Work.Command);
            _store.Saved.Account.ShouldBe(FakeAgentAccounts.Work.Command);
            _store.Saved.Conversations.ShouldHaveSingleItem().Account.ShouldBe(FakeAgentAccounts.Personal.Command);
            await _session.DidNotReceive().DisposeAsync();
            _sessions.Created.Select(created => created.Command).ShouldBe([FakeAgentAccounts.Personal.Command, FakeAgentAccounts.Work.Command]);
        });
    }

    [Fact(DisplayName = "Deve retomar uma conversa do histórico na conta em que ela foi feita")]
    [Trait("Category", "Success")]
    public async Task ResumeAsync_OtherAccount_ShouldSwitchAccount()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var conversation = new SavedConversation("s9", "Antiga", DateTimeOffset.UnixEpoch, [new SavedEntry(SavedEntryKind.User, "antiga")], FakeAgentAccounts.Work.Command);
            _store.Saved = _store.Saved with { Conversations = [conversation] };
            await OpenAsync();
            await _panel.NewSessionAsync();

            // Act
            await _panel.ResumeCommand.ExecuteAsync(conversation);
            await SendAsync("continua");

            // Assert
            _panel.Account!.Command.ShouldBe(FakeAgentAccounts.Work.Command);
            _sessions.Created.ShouldHaveSingleItem().Command.ShouldBe(FakeAgentAccounts.Work.Command);
            await _session.Received(1).StartAsync(_root, "s9", Arg.Any<CancellationToken>());
        });
    }

    [Fact(DisplayName = "Deve esconder o seletor quando só há uma conta")]
    [Trait("Category", "Success")]
    public async Task OpenSolutionAsync_SingleAccount_ShouldHideChoice()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            _accounts.Accounts.RemoveAt(1);

            // Act
            await OpenAsync();

            // Assert
            _panel.HasAccountChoice.ShouldBeFalse();
            _panel.Account!.Title.ShouldBe("Pessoal");
        });
    }

    [Fact(DisplayName = "Deve procurar as contas de novo com os comandos das configurações")]
    [Trait("Category", "Success")]
    public async Task ApplyAccountsAsync_NewCommands_ShouldSearchAgain()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await OpenAsync();

            // Act
            await _panel.ApplyAccountsAsync(["/opt/claude-cliente"]);
            await _panel.ApplyAccountsAsync(["/opt/claude-cliente"]);

            // Assert
            _accounts.Searches.Count.ShouldBe(2);
            _accounts.Searches[^1].ShouldBe(["/opt/claude-cliente"]);
            _panel.Account!.Command.ShouldBe(FakeAgentAccounts.Personal.Command);
        });
    }
}