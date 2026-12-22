using Csharp.Editor.App.Features.Claude;
using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Core.Agent;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.UnitTests.App.Features.Shell;
using Csharp.Editor.UnitTests.Fakers;

using NSubstitute;

namespace Csharp.Editor.UnitTests.App.Features.Claude;

/// <summary>Conversas em abas: cada uma com o seu agente, e uma fila de revisão só para todas.</summary>
public sealed class ClaudeTabsTests : IAsyncDisposable
{
    private const string Original = "class Order\n{\n    void Place() { }\n}\n";

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"claude-tabs-{Guid.NewGuid():N}");
    private readonly SingleThreadDispatcher _ui = new();
    private readonly DocumentSyncFeature _sync = new();
    private readonly FakeAgentSessions _sessions = new(FakeAgentSessions.Working);
    private readonly ShellHarness.InMemoryClaudeStore _store = new();
    private readonly ClaudePanelViewModel _panel;
    private readonly string _file;

    public ClaudeTabsTests()
    {
        Directory.CreateDirectory(_root);
        _file = Path.Combine(_root, "Order.cs");
        File.WriteAllText(_file, Original);
        var accounts = new FakeAgentAccounts { Accounts = { FakeAgentAccounts.Personal } };
        _panel = new ClaudePanelViewModel(_sessions, accounts, new EditorWorkspaceViewModel(_sync), _ui, _store);
        _store.Saved = _store.Saved with { IsTrusted = true };
    }

    private CancellationToken Token => TestContext.Current.CancellationToken;

    private Task SendAsync(string text)
    {
        _panel.Active!.Input = text;
        return _panel.SendAsync();
    }

    /// <summary>Entrega os eventos pelo agente da aba e deixa a UI processá-los.</summary>
    private static async Task RaiseAsync(IAgentSession session, params AgentEvent[] events)
    {
        foreach (var received in events)
            session.EventReceived += Raise.Event<Action<AgentEvent>>(received);

        await Task.Yield();
    }

    private async Task UntilAsync(Func<bool> condition)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Token);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition())
            await Task.Delay(5, limit.Token);
    }

    /// <summary>Conversa respondida, com id dado pelo Claude Code.</summary>
    private async Task<IAgentSession> ConverseAsync(string text, string sessionId)
    {
        await SendAsync(text);
        var session = _sessions.Sessions[^1];
        await RaiseAsync(session, new AgentSessionStarted(sessionId, "claude-opus-5-5", false, "2.1"), new AgentTurnFinished(AgentTurnOutcome.Completed, null));
        return session;
    }

    private static SavedConversation Saved(string sessionId, string title) =>
        new(sessionId, title, DateTimeOffset.UnixEpoch, [new SavedEntry(SavedEntryKind.User, title)], FakeAgentAccounts.Personal.Command);

    [Fact(DisplayName = "Deve abrir uma aba nova com processo próprio quando a atual já tem conversa")]
    [Trait("Category", "Success")]
    public async Task NewSessionAsync_ConversationStarted_ShouldOpenTabWithOwnSession()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await _panel.OpenSolutionAsync(_root, "Amostra");
            await ConverseAsync("primeira", "s1");

            // Act
            await _panel.NewSessionAsync();
            await SendAsync("segunda");

            // Assert
            _panel.Tabs.Select(tab => tab.Title).ShouldBe(["primeira", "segunda"]);
            _panel.Active.ShouldBe(_panel.Tabs[1]);
            _panel.Tabs[1].IsActive.ShouldBeTrue();
            _panel.Tabs[0].IsActive.ShouldBeFalse();
            _sessions.Sessions.Count.ShouldBe(2);
            await _sessions.Sessions[0].DidNotReceive().SendAsync("segunda", Arg.Any<CancellationToken>());
            await _sessions.Sessions[1].Received(1).SendAsync("segunda", Arg.Any<CancellationToken>());
        });
    }

    [Fact(DisplayName = "Não deve abrir outra aba quando a atual ainda está vazia")]
    [Trait("Category", "Failed")]
    public async Task NewSessionAsync_EmptyTab_ShouldKeepIt()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await _panel.OpenSolutionAsync(_root, "Amostra");

            // Act
            await _panel.NewSessionAsync();

            // Assert
            _panel.Tabs.ShouldHaveSingleItem().Title.ShouldBe(ClaudeConversationViewModel.NewTitle);
        });
    }

    [Fact(DisplayName = "Deve guardar a conversa e encerrar o processo ao fechar a aba, deixando uma vazia no lugar da última")]
    [Trait("Category", "Success")]
    public async Task CloseTabAsync_LastTab_ShouldSaveStopAndLeaveEmptyTab()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await _panel.OpenSolutionAsync(_root, "Amostra");
            var session = await ConverseAsync("primeira", "s1");

            // Act
            await _panel.CloseActiveTabAsync();

            // Assert
            await session.Received(1).DisposeAsync();
            _store.Saved.Conversations.ShouldHaveSingleItem().SessionId.ShouldBe("s1");
            _store.Saved.OpenTabs.ShouldBeEmpty();
            _panel.Tabs.ShouldHaveSingleItem().IsConversationEmpty.ShouldBeTrue();
        });
    }

    [Fact(DisplayName = "Deve ir para a aba vizinha ao fechar a aba atual do meio")]
    [Trait("Category", "Success")]
    public async Task CloseTabAsync_MiddleTab_ShouldSelectNeighbor()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            _store.Saved = _store.Saved with { Conversations = [Saved("s1", "um"), Saved("s2", "dois"), Saved("s3", "três")], OpenTabs = ["s1", "s2", "s3"], ActiveTab = "s2" };
            await _panel.OpenSolutionAsync(_root, "Amostra");

            // Act
            await _panel.CloseActiveTabAsync();

            // Assert
            _panel.Tabs.Select(tab => tab.Title).ShouldBe(["um", "três"]);
            _panel.Active!.Title.ShouldBe("três");
            _store.Saved.OpenTabs.ShouldBe(["s1", "s3"]);
        });
    }

    [Fact(DisplayName = "Deve reabrir a solução com as mesmas abas, na mesma ordem e na mesma aba à vista")]
    [Trait("Category", "Success")]
    public async Task OpenSolutionAsync_SavedTabs_ShouldRestoreOrderAndActive()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await _panel.OpenSolutionAsync(_root, "Amostra");
            await ConverseAsync("primeira", "s1");
            await _panel.NewSessionAsync();
            await ConverseAsync("segunda", "s2");
            _panel.SelectTabCommand.Execute(_panel.Tabs[0]);
            await _panel.CloseSolutionAsync();

            // Act
            await _panel.OpenSolutionAsync(_root, "Amostra");
            await SendAsync("continua");

            // Assert
            _panel.Tabs.Select(tab => tab.Title).ShouldBe(["primeira", "segunda"]);
            _panel.Active!.Title.ShouldBe("primeira");
            await _sessions.Sessions[^1].Received(1).StartAsync(_root, "s1", Arg.Any<CancellationToken>());
        });
    }

    [Fact(DisplayName = "Deve abrir a conversa do histórico numa aba, no lugar da aba vazia, ou ir para ela se já estiver aberta")]
    [Trait("Category", "Success")]
    public async Task ResumeAsync_History_ShouldOpenOrFocusTab()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            _store.Saved = _store.Saved with { Conversations = [Saved("s1", "um"), Saved("s2", "dois")], OpenTabs = [] };
            await _panel.OpenSolutionAsync(_root, "Amostra");

            // Act
            await _panel.ResumeCommand.ExecuteAsync(_panel.History[1]);
            await _panel.ResumeCommand.ExecuteAsync(_panel.History[0]);
            await _panel.ResumeCommand.ExecuteAsync(_panel.History.Single(conversation => conversation.SessionId == "s2"));

            // Assert
            _panel.Tabs.Select(tab => tab.Title).ShouldBe(["dois", "um"]);
            _panel.Active!.Title.ShouldBe("dois");
        });
    }

    [Fact(DisplayName = "Deve circular entre as abas para a frente e para trás")]
    [Trait("Category", "Success")]
    public async Task SelectNextTab_AtEnd_ShouldWrapAround()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            _store.Saved = _store.Saved with { Conversations = [Saved("s1", "um"), Saved("s2", "dois")], OpenTabs = ["s1", "s2"], ActiveTab = "s2" };
            await _panel.OpenSolutionAsync(_root, "Amostra");

            // Act
            _panel.SelectNextTab();
            var afterNext = _panel.Active!.Title;
            _panel.SelectPreviousTab();

            // Assert
            afterNext.ShouldBe("um");
            _panel.Active!.Title.ShouldBe("dois");
        });
    }

    [Fact(DisplayName = "Deve marcar no editor de qual conversa vem a edição quando há mais de uma aba")]
    [Trait("Category", "Success")]
    public async Task DecideAsync_TwoTabs_ShouldLabelReviewWithSource()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await _panel.OpenSolutionAsync(_root, "Amostra");
            await ConverseAsync("refatore", "s1");
            var first = _panel.Active!;
            await _panel.NewSessionAsync();
            await SendAsync("outra");

            // Act
            var deciding = first.DecideAsync(new AgentEditRequest("t1", "Edit", _file, "Place", "Submit", false), Token);
            await UntilAsync(() => _panel.Reviews.Current is not null);
            var source = _panel.Reviews.Current!.SourceText;
            _panel.Reviews.Reject();
            await deciding;

            // Assert
            source.ShouldBe("na conversa “refatore”");
        });
    }

    [Fact(DisplayName = "Não deve tirar do editor a edição aceita de uma aba quando outra termina o turno")]
    [Trait("Category", "Failed")]
    public async Task TurnFinished_OtherTab_ShouldKeepAcceptedReview()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await _panel.OpenSolutionAsync(_root, "Amostra");
            await SendAsync("refatore");
            var first = _panel.Active!;
            await _panel.NewSessionAsync();
            await SendAsync("outra");
            var other = _sessions.Sessions[1];
            var deciding = first.DecideAsync(new AgentEditRequest("t1", "Edit", _file, "Place", "Submit", false), Token);
            await UntilAsync(() => _panel.Reviews.Current is not null);
            var tab = _panel.Editor.ActiveTab!;
            _panel.Reviews.Accept();
            await deciding;

            // Act
            await RaiseAsync(other, new AgentTurnFinished(AgentTurnOutcome.Completed, null));
            await Task.Delay(50, Token);

            // Assert
            tab.Review.ShouldNotBeNull();
            first.IsRunning.ShouldBeTrue();
            _panel.Active!.IsRunning.ShouldBeFalse();
        });
    }

    [Fact(DisplayName = "Deve encerrar o processo de todas as abas ao sair da IDE")]
    [Trait("Category", "Success")]
    public async Task ShutdownAsync_TwoTabs_ShouldDisposeEverySession()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await _panel.OpenSolutionAsync(_root, "Amostra");
            await ConverseAsync("primeira", "s1");
            await _panel.NewSessionAsync();
            await ConverseAsync("segunda", "s2");

            // Act
            await _panel.ShutdownAsync();

            // Assert
            foreach (var session in _sessions.Sessions)
                await session.Received(1).DisposeAsync();

            _store.Saved.OpenTabs.ShouldBe(["s1", "s2"]);
        });
    }

    private static readonly AgentCapabilities Capabilities = new(
        [new AgentModel("default", "Default (recommended)", null, ["low", "high"]), new AgentModel("sonnet", "Sonnet 5.6", null, ["low", "high"]), new AgentModel("haiku", "Haiku 5.5", null, [])],
        "claude-opus-5-6",
        "high");

    [Fact(DisplayName = "Deve abrir a primeira conversa com o modelo e o esforço escolhidos antes dela")]
    [Trait("Category", "Success")]
    public async Task SelectModel_BeforeFirstMessage_ShouldStartWithChoice()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await _panel.OpenSolutionAsync(_root, "Amostra");
            var tab = _panel.Active!;

            // Act
            await _panel.SelectModelCommand.ExecuteAsync(tab.Models.Single(choice => choice.Value == "sonnet"));
            await _panel.SelectEffortCommand.ExecuteAsync(tab.Efforts.Single(choice => choice.Value == "max"));
            await SendAsync("oi");

            // Assert
            _sessions.Created.ShouldHaveSingleItem().ShouldBe(new AgentSessionOptions(FakeAgentAccounts.Personal.Command, "sonnet", "max"));
            (tab.ModelLabel, tab.EffortLabel).ShouldBe(("Sonnet", "Esforço máximo"));
            (_store.Saved.Model, _store.Saved.Effort).ShouldBe(("sonnet", "max"));
            await _sessions.Sessions[0].DidNotReceive().SetModelAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact(DisplayName = "Deve trocar o modelo da conversa aberta pelo processo dela e levar a escolha às abas novas")]
    [Trait("Category", "Success")]
    public async Task SelectModel_OpenConversation_ShouldAskSessionAndBeDefault()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await _panel.OpenSolutionAsync(_root, "Amostra");
            var session = await ConverseAsync("primeira", "s1");

            // Act
            await _panel.SelectModelCommand.ExecuteAsync(_panel.Active!.Models.Single(choice => choice.Value == "haiku"));
            await _panel.NewSessionAsync();
            await SendAsync("segunda");

            // Assert
            await session.Received(1).SetModelAsync("haiku", Arg.Any<CancellationToken>());
            _sessions.Created[^1].Model.ShouldBe("haiku");
        });
    }

    [Fact(DisplayName = "Deve trocar a lista mínima pelos modelos da conta e mostrar o esforço em uso")]
    [Trait("Category", "Success")]
    public async Task Capabilities_Received_ShouldRefreshChoicesOfAccountTabs()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await _panel.OpenSolutionAsync(_root, "Amostra");
            var fallback = _panel.Active!.Models.Select(choice => choice.Label).ToList();
            await SendAsync("primeira");
            var first = _panel.Active!;
            await _panel.NewSessionAsync();

            // Act
            await RaiseAsync(_sessions.Sessions[0], Capabilities, new AgentSessionStarted("s1", "claude-opus-5-6", false, "2.1"));

            // Assert
            fallback.ShouldBe(["Padrão (recomendado)", "Opus", "Sonnet", "Haiku"]);
            _panel.Active!.Models.Select(choice => choice.Label).ShouldBe(["Padrão (recomendado)", "Sonnet 5.6", "Haiku 5.5"]);
            (first.ModelLabel, first.EffortLabel).ShouldBe(("Opus 5.6", "Esforço alto"));
            first.Efforts.Single(choice => choice.IsSelected).Value.ShouldBe("high");
        });
    }

    [Fact(DisplayName = "Deve esconder o esforço quando o modelo escolhido não tem níveis")]
    [Trait("Category", "Success")]
    public async Task SelectModel_WithoutEffortLevels_ShouldHideEffort()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await _panel.OpenSolutionAsync(_root, "Amostra");
            await SendAsync("primeira");
            await RaiseAsync(_sessions.Sessions[0], Capabilities);

            // Act
            await _panel.SelectModelCommand.ExecuteAsync(_panel.Active!.Models.Single(choice => choice.Value == "haiku"));

            // Assert
            _panel.Active!.HasEffort.ShouldBeFalse();
        });
    }

    [Fact(DisplayName = "Deve mostrar o motivo quando o Claude Code recusa o modelo")]
    [Trait("Category", "Failed")]
    public async Task SelectModel_Refused_ShouldShowProblem()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await _panel.OpenSolutionAsync(_root, "Amostra");
            var session = await ConverseAsync("primeira", "s1");
            session.SetModelAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Csharp.Editor.Core.Common.Error.Validation("O Claude Code recusou a troca: modelo inválido", Csharp.Editor.Protocol.Agent.ClaudeCodes.Refused));

            // Act
            await _panel.SelectModelCommand.ExecuteAsync(_panel.Active!.Models.Single(choice => choice.Value == "opus"));

            // Assert
            _panel.Active!.Problem.ShouldBe("O Claude Code recusou a troca: modelo inválido");
        });
    }

    private static AgentContextChanged Context(long used) =>
        new(new AgentContext(used, 400_000, 367_000, [new AgentContextPart("messages", "Messages", used - 3_000), new AgentContextPart("system_prompt", "System prompt", 3_000)]));

    [Theory(DisplayName = "Deve mostrar a ocupação do contexto e mudar de cor a partir de 70% e de 90%")]
    [Trait("Category", "Success")]
    [InlineData(152_000, "38%", false, false)]
    [InlineData(300_000, "75%", true, false)]
    [InlineData(372_000, "93%", false, true)]
    public async Task ContextChanged_ShouldShowMeter(long used, string percent, bool filling, bool full)
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await _panel.OpenSolutionAsync(_root, "Amostra");
            await SendAsync("primeira");

            // Act
            await RaiseAsync(_sessions.Sessions[0], Context(used));

            // Assert
            var tab = _panel.Active!;
            tab.HasContextWindow.ShouldBeTrue();
            (tab.ContextPercent, tab.IsContextFilling, tab.IsContextFull).ShouldBe((percent, filling, full));
            tab.ContextParts.Select(row => row.Label).ShouldBe(["Mensagens", "Prompt do sistema"]);
            tab.AutoCompactText.ShouldBe("Perto de 367 mil tokens, o Claude resume a conversa sozinho para continuar.");
        });
    }

    [Fact(DisplayName = "Deve mostrar os limites da conta em todas as abas dela, inclusive nas novas")]
    [Trait("Category", "Success")]
    public async Task UsageChanged_ShouldReachEveryTabOfAccount()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await _panel.OpenSolutionAsync(_root, "Amostra");
            await SendAsync("primeira");
            var first = _panel.Active!;
            await _panel.NewSessionAsync();
            var second = _panel.Active!;

            // Act
            await RaiseAsync(_sessions.Sessions[0], new AgentUsageChanged(new AgentUsage(false, new AgentLimit(0.3, null), new AgentLimit(0.85, null))));
            await _panel.NewSessionAsync();
            var third = _panel.Active!;

            // Assert
            foreach (var tab in new[] { first, second, third })
            {
                tab.UsageText.ShouldBe("Limite semanal: 85% usado");
                tab.IsUsageHigh.ShouldBeTrue();
                tab.Limits.Select(limit => (limit.Label, limit.Percent, limit.IsHigh)).ShouldBe([("Sessão de 5 horas", "30%", false), ("Semana", "85%", true)]);
            }
        });
    }

    [Fact(DisplayName = "Deve manter a janela que não veio na atualização com o valor anterior")]
    [Trait("Category", "Success")]
    public async Task UsageChanged_PartialUpdate_ShouldKeepOtherWindow()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await _panel.OpenSolutionAsync(_root, "Amostra");
            await SendAsync("primeira");
            var session = _sessions.Sessions[0];
            await RaiseAsync(session, new AgentUsageChanged(new AgentUsage(false, new AgentLimit(0.1, null), new AgentLimit(0.2, null))));

            // Act
            await RaiseAsync(session, new AgentUsageChanged(new AgentUsage(false, new AgentLimit(0.5, null), null)));

            // Assert
            _panel.Active!.Limits.Select(limit => limit.Percent).ShouldBe(["50%", "20%"]);
            _panel.Active!.UsageText.ShouldBe("Limite de 5 h: 50% usado");
        });
    }

    [Fact(DisplayName = "Deve avisar na conversa quando o limite do plano for atingido")]
    [Trait("Category", "Failed")]
    public async Task UsageChanged_Blocked_ShouldShowProblem()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await _panel.OpenSolutionAsync(_root, "Amostra");
            await SendAsync("primeira");

            // Act
            await RaiseAsync(_sessions.Sessions[0], new AgentUsageChanged(new AgentUsage(true, new AgentLimit(1, null), null)));

            // Assert
            _panel.Active!.Problem.ShouldBe("O limite do seu plano foi atingido.");
            _panel.Active!.UsageText.ShouldBe("Limite do plano atingido");
            _panel.Active!.IsUsageHigh.ShouldBeTrue();
        });
    }

    [Fact(DisplayName = "Deve mostrar os tokens lidos e escritos na última resposta")]
    [Trait("Category", "Success")]
    public async Task TurnFinished_WithTokens_ShouldShowLastResponse()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            await _panel.OpenSolutionAsync(_root, "Amostra");
            await SendAsync("primeira");

            // Act
            await RaiseAsync(_sessions.Sessions[0], new AgentTurnFinished(AgentTurnOutcome.Completed, null, new AgentTokens(2, 9_626, 19_070, 412)));

            // Assert
            (_panel.Active!.LastRead, _panel.Active!.LastWritten).ShouldBe(("28,7 mil tokens, 9,6 mil do cache", "412 tokens"));
        });
    }

    public async ValueTask DisposeAsync()
    {
        _ui.Dispose();
        await _sync.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }
}