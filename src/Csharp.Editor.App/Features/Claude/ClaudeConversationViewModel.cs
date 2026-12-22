using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.Core.Agent;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.App.Features.Claude;

/// <summary>
/// Uma aba do painel do Claude: a conversa, o processo dela e os pedidos de aprovação (ADR-0018). Cada aba
/// tem conta, processo e canal de aprovação próprios. Os eventos chegam do processo em outra thread e entram
/// em lote na UI thread; todo o resto roda nela.
/// </summary>
internal sealed partial class ClaudeConversationViewModel : ObservableObject
{
    public const string NewTitle = "Nova conversa";

    private static readonly HashSet<string> ReadOnlyTools = new(StringComparer.Ordinal) { "Read", "Grep", "Glob", "LS", "WebFetch", "WebSearch", "TodoWrite" };

    private readonly ClaudePanelViewModel _panel;
    private readonly Lock _inboxGate = new();
    private readonly HashSet<string> _allowedForSession = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ToolItem> _tools = new(StringComparer.Ordinal);
    private readonly Queue<(UserMessageItem Item, string Message)> _queue = new();
    private readonly HashSet<string> _mayChangeFiles = new(StringComparer.Ordinal);
    private List<AgentEvent> _inbox = [];
    private IAgentSession? _session;
    private string? _sessionId;
    private bool _isStarted;
    private bool _apiKeyWarned;
    private bool _isClosed;
    private int _generation;

    public ClaudeConversationViewModel(ClaudePanelViewModel panel, ClaudeAccountOption? account, string? model = null, string? effort = null)
    {
        _panel = panel;
        Account = account;
        (ModelChoice, EffortChoice) = (model, effort);
        Items.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsConversationEmpty));
        RefreshChoices();
        ShowLimits(_panel.UsageFor(account?.Command));
    }

    public ObservableCollection<ConversationItem> Items { get; } = [];

    /// <summary>Conta da conversa. Só muda enquanto ela não começou.</summary>
    [ObservableProperty]
    public partial ClaudeAccountOption? Account { get; private set; }

    /// <summary>Primeira mensagem, para a aba e o histórico.</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = NewTitle;

    [ObservableProperty]
    public partial bool IsActive { get; set; }

    [ObservableProperty]
    public partial string Input { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsRunning { get; private set; }

    /// <summary>O que o Claude está fazendo agora ("Pensando", "Esperando sua revisão").</summary>
    [ObservableProperty]
    public partial string? Activity { get; private set; }

    /// <summary>Há um pedido desta conversa esperando o usuário: a aba avisa mesmo sem estar à vista.</summary>
    [ObservableProperty]
    public partial bool NeedsAttention { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string? Problem { get; private set; }

    public bool HasProblem => Problem is not null;

    /// <summary>A conta não está conectada: o aviso oferece abrir o Claude Code no terminal para entrar.</summary>
    [ObservableProperty]
    public partial bool NeedsLogin { get; private set; }

    partial void OnProblemChanged(string? value) => NeedsLogin = false;

    /// <summary>Modelo em uso, como o Claude Code informou ao começar (<c>Opus 5.6</c>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModelLabel))]
    public partial string? Model { get; private set; }

    /// <summary>Ocupação da janela de contexto, como o Claude Code informou por último.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasContextWindow), nameof(ContextFraction), nameof(ContextPercent), nameof(ContextSummary), nameof(ContextTip),
        nameof(IsContextFilling), nameof(IsContextFull), nameof(ContextParts), nameof(AutoCompactText))]
    public partial AgentContext? Context { get; private set; }

    public bool HasContextWindow => Context is not null;

    public double ContextFraction => Context?.Fraction ?? 0;

    public string? ContextPercent => Context is { } context ? ClaudeUsageText.Percent(context.Fraction) : null;

    public string? ContextSummary => Context is { } context
        ? $"{ClaudeUsageText.Tokens(context.UsedTokens)} de {ClaudeUsageText.Tokens(context.MaxTokens)} tokens"
        : null;

    public string? ContextTip => Context is { } context
        ? $"Contexto: {ClaudeUsageText.Percent(context.Fraction)} usado. Clique para ver o que ocupa a janela e os limites do plano."
        : null;

    /// <summary>Passou de 70%: hora de pensar em começar outra conversa.</summary>
    public bool IsContextFilling => Context?.Fraction >= 0.7 && !IsContextFull;

    /// <summary>Passou de 90%: o Claude vai resumir a conversa em breve.</summary>
    public bool IsContextFull => Context?.Fraction >= 0.9;

    public IReadOnlyList<ClaudeUsageRow> ContextParts =>
        Context?.Parts.Select(part => new ClaudeUsageRow(ClaudeUsageText.PartName(part), ClaudeUsageText.Tokens(part.Tokens))).ToList() ?? [];

    public string? AutoCompactText => Context switch
    {
        { AutoCompactAt: { } at } => $"Perto de {ClaudeUsageText.Tokens(at)} tokens, o Claude resume a conversa sozinho para continuar.",
        not null => "A compactação automática está desligada: perto do limite, comece uma conversa nova.",
        null => null,
    };

    /// <summary>Limites do plano da conta desta aba (5 horas e semana).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLimits))]
    public partial IReadOnlyList<ClaudeLimitRow> Limits { get; private set; } = [];

    public bool HasLimits => Limits.Count > 0;

    /// <summary>Tokens da última resposta.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastResponse), nameof(LastRead), nameof(LastWritten))]
    public partial AgentTokens? LastResponse { get; private set; }

    public bool HasLastResponse => LastResponse is not null;

    public string? LastRead => LastResponse is { } tokens
        ? tokens.CacheRead > 0
            ? $"{ClaudeUsageText.Tokens(tokens.Read)} tokens, {ClaudeUsageText.Tokens(tokens.CacheRead)} do cache"
            : $"{ClaudeUsageText.Tokens(tokens.Read)} tokens"
        : null;

    public string? LastWritten => LastResponse is { } tokens ? $"{ClaudeUsageText.Tokens(tokens.Output)} tokens" : null;

    /// <summary>Modelo escolhido no seletor; nulo segue o padrão da conta.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModelLabel))]
    public partial string? ModelChoice { get; private set; }

    /// <summary>Esforço escolhido no seletor; nulo segue o padrão da conta.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EffortLabel))]
    public partial string? EffortChoice { get; private set; }

    /// <summary>Esforço que o Claude Code informou estar valendo, para mostrar quando não há escolha.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EffortLabel))]
    public partial string? CurrentEffort { get; private set; }

    public ObservableCollection<ClaudeChoice> Models { get; } = [];

    public ObservableCollection<ClaudeChoice> Efforts { get; } = [];

    /// <summary>O modelo escolhido aceita níveis de esforço.</summary>
    public bool HasEffort => Efforts.Count > 0;

    public string ModelLabel =>
        Models.FirstOrDefault(choice => choice.Value == ModelChoice) is { } chosen && ModelChoice != ClaudeChoices.DefaultModel
            ? chosen.Label
            : Model ?? "Modelo padrão";

    public string EffortLabel => (EffortChoice ?? CurrentEffort) is { } effort
        ? $"Esforço {ClaudeChoices.EffortLabel(effort).ToLowerInvariant()}"
        : "Esforço padrão";

    /// <summary>
    /// Escolha do seletor. Com o processo aberto, a troca vai para ele e vale a partir da próxima mensagem;
    /// sem processo, entra quando ele abrir.
    /// </summary>
    public async Task ChooseModelAsync(string model)
    {
        ModelChoice = model;
        RefreshChoices();
        if (_session is { } session && await session.SetModelAsync(model, CancellationToken.None) is { IsFailure: true } failed)
            ShowChoiceFailure(failed.Error);
    }

    public async Task ChooseEffortAsync(string effort)
    {
        EffortChoice = effort;
        RefreshChoices();
        if (_session is { } session && await session.SetEffortAsync(effort, CancellationToken.None) is { IsFailure: true } failed)
            ShowChoiceFailure(failed.Error);
    }

    /// <summary>Sem resposta do processo a troca ainda vale no próximo; só a recusa aparece.</summary>
    private void ShowChoiceFailure(Csharp.Editor.Core.Common.Error error)
    {
        if (error.Code == Csharp.Editor.Protocol.Agent.ClaudeCodes.Refused)
            Problem = error.Message;
    }

    /// <summary>Monta as listas com o que a conta oferece (ou a lista mínima) e marca o que está escolhido.</summary>
    public void RefreshChoices()
    {
        var models = _panel.ModelsFor(Account?.Command);
        Rebuild(Models, models.Select(model => new ClaudeChoice(model.Value, ClaudeChoices.ModelLabel(model))), ModelChoice ?? ClaudeChoices.DefaultModel);
        var levels = models.FirstOrDefault(model => model.Value == (ModelChoice ?? ClaudeChoices.DefaultModel))?.EffortLevels
            ?? models.FirstOrDefault()?.EffortLevels
            ?? [];
        Rebuild(Efforts, levels.Select(level => new ClaudeChoice(level, ClaudeChoices.EffortLabel(level))), EffortChoice ?? CurrentEffort);
        OnPropertyChanged(nameof(HasEffort));
        OnPropertyChanged(nameof(ModelLabel));
        OnPropertyChanged(nameof(EffortLabel));
    }

    private static void Rebuild(ObservableCollection<ClaudeChoice> target, IEnumerable<ClaudeChoice> choices, string? selected)
    {
        target.Clear();
        foreach (var choice in choices)
        {
            choice.IsSelected = choice.Value == selected;
            target.Add(choice);
        }
    }

    [ObservableProperty]
    public partial string? UsageText { get; private set; }

    [ObservableProperty]
    public partial bool IsUsageHigh { get; private set; }

    /// <summary>Grava as edições sem mostrar o diff antes. Só para esta conversa, e só dentro da solução.</summary>
    [ObservableProperty]
    public partial bool AutoApproveEdits { get; set; }

    public bool IsConversationEmpty => Items.Count == 0;

    /// <summary>A conversa já tem mensagens ou está rodando: trocar de conta aqui abre outra aba.</summary>
    public bool HasStarted => Items.Count > 0 || IsRunning;

    public string? SessionId => _sessionId;

    partial void OnIsRunningChanged(bool value) => _panel.ConversationChanged(this);

    /// <summary>Troca a conta de uma conversa que ainda não começou; o processo antigo, se houver, é encerrado.</summary>
    public async Task UseAccountAsync(ClaudeAccountOption account)
    {
        Account = account;
        RefreshChoices();
        ShowLimits(_panel.UsageFor(account.Command));
        Context = null;
        LastResponse = null;
        await DropSessionAsync();
    }

    /// <summary>Envia o que está na caixa. Durante uma resposta, a mensagem espera a vez.</summary>
    public async Task SendAsync()
    {
        var text = Input.Trim();
        if (text.Length == 0 || !_panel.IsReady || _isClosed)
            return;

        Input = string.Empty;
        var (message, labels) = _panel.ComposeMessage(text);
        await SubmitAsync(text, message, labels);
    }

    /// <summary>Pedido montado pela IDE (corrigir um problema), sem mexer no que está na caixa.</summary>
    public Task AskAsync(string text) => _isClosed ? Task.CompletedTask : SubmitAsync(text, text, []);

    public Task StopAsync()
    {
        Activity = "Parando";
        return _session?.InterruptAsync(CancellationToken.None) ?? Task.CompletedTask;
    }

    private async Task SubmitAsync(string text, string message, IReadOnlyList<string> labels)
    {
        var item = new UserMessageItem(text, labels) { IsQueued = IsRunning };
        Items.Add(item);
        if (Title == NewTitle)
            Title = ShortTitle(text);

        if (IsRunning)
        {
            _queue.Enqueue((item, message));
            return;
        }

        await DeliverAsync(item, message);
    }

    private async Task DeliverAsync(UserMessageItem item, string message)
    {
        var generation = _generation;
        IsRunning = true;
        item.IsQueued = false;
        Problem = null;
        Activity = "Iniciando";
        var saved = await _panel.Editor.SaveAllAsync();
        if (generation != _generation)
            return;

        if (!saved)
        {
            Fail(_panel.Editor.Notice ?? "Não foi possível salvar os arquivos abertos.", item);
            return;
        }

        if (!_isStarted)
        {
            var started = await Session().StartAsync(_panel.Root!, _sessionId, CancellationToken.None);
            if (generation != _generation)
                return;

            if (started.IsFailure)
            {
                Fail(started.Error.Message, item);
                NeedsLogin = started.Error.Code == Csharp.Editor.Protocol.Agent.ClaudeCodes.NotLoggedIn;
                return;
            }

            _isStarted = true;
        }

        var sent = await Session().SendAsync(message, CancellationToken.None);
        if (generation != _generation)
            return;

        if (sent.IsFailure)
            Fail(sent.Error.Message, item);
        else
            Activity = "Pensando";
    }

    /// <summary>A mensagem não saiu: volta para a caixa, com o motivo à vista.</summary>
    private void Fail(string reason, UserMessageItem item)
    {
        LogFailed(_panel.Logger, reason);
        Problem = reason;
        Items.Remove(item);
        ReturnToInput([item.Text, .. TakeQueue()]);
        FinishTurn();
    }

    private IReadOnlyList<string> TakeQueue()
    {
        var texts = _queue.Select(queued => queued.Item.Text).ToList();
        foreach (var (item, _) in _queue)
            Items.Remove(item);

        _queue.Clear();
        return texts;
    }

    public void ReturnToInput(IEnumerable<string> texts) =>
        Input = string.Join("\n\n", texts.Append(Input).Where(text => text.Length > 0));

    /// <summary>A sessão nasce na primeira mensagem, com a conta da aba.</summary>
    private IAgentSession Session()
    {
        if (_session is { } current)
            return current;

        var session = _panel.Sessions.Create(new AgentSessionOptions(Account?.Command, ModelChoice, EffortChoice), DecideAsync);
        session.EventReceived += Receive;
        _session = session;
        return session;
    }

    private async Task DropSessionAsync()
    {
        if (_session is not { } session)
            return;

        _session = null;
        _isStarted = false;
        session.EventReceived -= Receive;
        await session.DisposeAsync();
    }

    /// <summary>
    /// Fecha a aba: encerra o processo e recusa o que estiver pendente. Depois disso, nada entra nem sai:
    /// um evento atrasado não tem mais onde aparecer.
    /// </summary>
    public async Task CloseAsync()
    {
        _generation++;
        _isClosed = true;
        CancelDecisions();
        _queue.Clear();
        IsRunning = false;
        Activity = null;
        await DropSessionAsync();
        await _panel.Reviews.FinishAllAsync(this);
    }

    /// <summary>Remonta na tela uma conversa guardada; o Claude Code só a retoma no próximo envio.</summary>
    public void Show(SavedConversation conversation)
    {
        _sessionId = conversation.SessionId;
        Title = conversation.Title;
        foreach (var entry in conversation.Entries)
        {
            Items.Add(entry.Kind switch
            {
                SavedEntryKind.User => new UserMessageItem(entry.Text, entry.Detail is { } label ? [label] : []),
                SavedEntryKind.Assistant => new AssistantMessageItem { Text = entry.Text, IsCompleted = true },
                SavedEntryKind.Tool => new ToolItem(string.Empty, entry.Text, entry.Detail, null, isNested: false) { State = entry.ToolState },
                _ => new NoticeItem(entry.Text, entry.IsError),
            });
        }
    }

    /// <summary>O que guardar da conversa; nada enquanto o Claude Code não deu um id a ela.</summary>
    public SavedConversation? ToSaved(DateTimeOffset now)
    {
        if (_sessionId is not { } sessionId || Items.OfType<UserMessageItem>().FirstOrDefault() is not { } first)
            return null;

        var title = ShortTitle(first.Text);
        var entries = Items.Select(ToEntry).OfType<SavedEntry>().ToList();
        return new SavedConversation(sessionId, title, now, entries, Account?.Command);
    }

    private static string ShortTitle(string text)
    {
        var title = text.ReplaceLineEndings(" ");
        return title.Length > 80 ? string.Concat(title.AsSpan(0, 80), "…") : title;
    }

    private static SavedEntry? ToEntry(ConversationItem item) => item switch
    {
        UserMessageItem user => new SavedEntry(SavedEntryKind.User, user.Text, user.Context.FirstOrDefault()),
        AssistantMessageItem { Text.Length: > 0 } assistant => new SavedEntry(SavedEntryKind.Assistant, assistant.Text),
        ToolItem tool => new SavedEntry(SavedEntryKind.Tool, tool.Verb, tool.Target) { ToolState = tool.State },
        NoticeItem notice => new SavedEntry(SavedEntryKind.Notice, notice.Text, IsError: notice.IsError),
        _ => null,
    };

    /// <summary>
    /// Pedido de aprovação do Claude Code, em thread de background. Edição vai para o editor; o resto vira
    /// cartão na conversa. Cancelado quando ele para de esperar.
    /// </summary>
    public Task<AgentPermissionDecision> DecideAsync(AgentPermissionRequest request, CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<AgentPermissionDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
        _panel.Ui.Post(async () =>
        {
            try
            {
                var decision = await DecideOnUiAsync(request, cancellationToken);
                if (decision is AgentPermissionDecision.Deny && _tools.TryGetValue(request.ToolUseId, out var refused))
                    refused.IsRefused = true;

                completion.SetResult(decision);
            }
            catch (OperationCanceledException)
            {
                completion.SetCanceled(cancellationToken);
            }
            catch (Exception exception)
            {
                completion.SetException(exception);
            }
        });
        return completion.Task;
    }

    private async Task<AgentPermissionDecision> DecideOnUiAsync(AgentPermissionRequest request, CancellationToken cancellationToken)
    {
        if (_isClosed)
            return new AgentPermissionDecision.Deny("A conversa foi fechada na IDE.");

        var filePath = request switch
        {
            AgentEditRequest edit => edit.FilePath,
            AgentWriteRequest write => write.FilePath,
            _ => null,
        };

        if (filePath is not null)
        {
            if (AutoApproveEdits && CanAutoApprove(filePath))
                return AgentPermissionDecision.Allowed;

            Activity = "Esperando sua revisão";
            NeedsAttention = true;
            try
            {
                if (await _panel.Reviews.ReviewAsync(request, filePath, this, _panel.SourceOf(this), cancellationToken) is { } reviewed)
                    return reviewed;
            }
            finally
            {
                NeedsAttention = false;
            }
        }

        var root = _panel.Root;
        return request switch
        {
            AgentQuestionRequest questions => await AskAsync(new QuestionsItem(questions.Questions), cancellationToken),
            AgentPlanRequest plan => await AskAsync(new PlanApprovalItem(plan.Plan), cancellationToken),
            AgentCommandRequest command => await ApproveActionAsync("Executar este comando?", command.Description, command.Command, request, cancellationToken),
            AgentQueryRequest query => await ApproveQueryAsync(query, cancellationToken),
            AgentToolRequest tool => await ApproveActionAsync($"Permitir {tool.ToolName}?", null, tool.Input, request, cancellationToken),
            AgentEditRequest edit => await ApproveActionAsync($"Editar {ToolCaption.Relative(edit.FilePath, root)}?", "Não foi possível mostrar o diff no editor.", $"{edit.OldText}\n→\n{edit.NewText}", request, cancellationToken),
            AgentWriteRequest write => await ApproveActionAsync($"Gravar {ToolCaption.Relative(write.FilePath, root)}?", "Não foi possível mostrar o diff no editor.", write.Content, request, cancellationToken),
            _ => new AgentPermissionDecision.Deny("Pedido desconhecido pela IDE."),
        };
    }

    private async Task<AgentPermissionDecision> ApproveActionAsync(string title, string? description, string content, AgentPermissionRequest request, CancellationToken cancellationToken)
    {
        var key = $"{request.ToolName}\n{content}";
        if (_allowedForSession.Contains(key))
            return AgentPermissionDecision.Allowed;

        return await AskAsync(new ActionApprovalItem(title, description, content, () => _allowedForSession.Add(key)), cancellationToken);
    }

    /// <summary>
    /// Consulta a banco (ADR-0024): a conexão que não deixa o Claude ver dados recusa sem cartão; nas outras, o cartão
    /// mostra o SQL e "sempre nesta conversa" vale para as próximas consultas à mesma conexão.
    /// </summary>
    private async Task<AgentPermissionDecision> ApproveQueryAsync(AgentQueryRequest query, CancellationToken cancellationToken)
    {
        var check = _panel.DatabaseQueries?.Invoke(query.Connection) ?? new DatabaseQueryCheck(query.Connection, "A IDE não tem conexões de banco.");
        if (check.Refusal is { } refusal)
            return new AgentPermissionDecision.Deny(refusal);

        var key = $"{query.ToolName}\n{check.Name}";
        if (_allowedForSession.Contains(key))
            return AgentPermissionDecision.Allowed;

        return await AskAsync(
            new ActionApprovalItem($"Consultar {check.Name}?", "Só leitura: até 50 linhas, numa transação desfeita em seguida.", query.Sql, () => _allowedForSession.Add(key)),
            cancellationToken);
    }

    private async Task<AgentPermissionDecision> AskAsync(DecisionItem item, CancellationToken cancellationToken)
    {
        InsertBeforeQueued(item);
        Activity = "Esperando você";
        NeedsAttention = true;
        await using var registration = cancellationToken.Register(() => _panel.Ui.Post(item.Cancel));
        try
        {
            return await item.Decision;
        }
        finally
        {
            NeedsAttention = Items.OfType<DecisionItem>().Any(other => other.IsPending);
            if (IsRunning)
                Activity = "Pensando";
        }
    }

    /// <summary>
    /// Só arquivo comum da solução. Em <c>.claude</c>, <c>.git</c>, <c>.mcp.json</c> e afins, uma edição pode
    /// virar comando executado sem perguntar: esses sempre passam pela revisão.
    /// </summary>
    private bool CanAutoApprove(string path)
    {
        if (_panel.Root is not { } root)
            return false;

        var relative = Path.GetRelativePath(root, Path.GetFullPath(path));
        return !Path.IsPathRooted(relative) && !relative.Split(Path.DirectorySeparatorChar).Any(part => part.StartsWith('.'));
    }

    /// <summary>Na thread de leitura: acumula e agenda uma única passada na UI thread.</summary>
    private void Receive(AgentEvent received)
    {
        lock (_inboxGate)
        {
            _inbox.Add(received);
            if (_inbox.Count > 1)
                return;
        }

        _panel.Ui.Post(Drain);
    }

    private void Drain()
    {
        List<AgentEvent> received;
        lock (_inboxGate)
            (received, _inbox) = (_inbox, []);

        if (_isClosed)
            return;

        foreach (var item in received)
            Apply(item);
    }

    private void Apply(AgentEvent received)
    {
        switch (received)
        {
            case AgentSessionStarted started:
                _sessionId = started.SessionId;
                Model = ModelName(started.Model);
                if (started.UsesApiKey && !_apiKeyWarned)
                {
                    _apiKeyWarned = true;
                    Items.Add(new NoticeItem("Esta conversa usa uma chave de API (ANTHROPIC_API_KEY), cobrada por uso, e não a sua assinatura.", isError: true));
                }

                break;
            case AgentContextChanged changed:
                Context = changed.Context;
                break;
            case AgentCapabilities capabilities:
                CurrentEffort = capabilities.Effort;
                _panel.RememberModels(Account?.Command, capabilities.Models);
                break;
            case AgentThinking:
                Activity = "Pensando";
                break;
            case AgentTextDelta delta:
                CurrentText().Text += delta.Text;
                Activity = "Escrevendo";
                break;
            case AgentTextCompleted completed:
                var text = CurrentText();
                (text.Text, text.IsCompleted) = (completed.Text, true);
                break;
            case AgentToolStarted started:
                AddTool(started.Call);
                break;
            case AgentToolFinished finished:
                _ = FinishToolAsync(finished);
                break;
            case AgentUsageChanged usage:
                ShowUsage(usage.Usage);
                break;
            case AgentTurnFinished finished:
                LastResponse = finished.Tokens ?? LastResponse;
                EndTurn(finished);
                break;
            case AgentProcessExited exited:
                ShowExit(exited.Detail);
                ReturnToInput(TakeQueue());
                FinishTurn();
                break;
        }
    }

    private void ShowExit(string? detail)
    {
        if (detail?.Contains("No conversation found", StringComparison.OrdinalIgnoreCase) == true)
        {
            (_sessionId, _isStarted) = (null, false);
            Problem = "O Claude Code não tem mais esta conversa. A próxima mensagem começa outra, sem o histórico acima.";
            return;
        }

        Problem = string.IsNullOrWhiteSpace(detail)
            ? "O Claude Code parou. Envie outra mensagem para retomar a conversa."
            : $"O Claude Code parou: {detail}";
    }

    private AssistantMessageItem CurrentText()
    {
        if (Items.ElementAtOrDefault(Items.Count - _queue.Count - 1) is AssistantMessageItem { IsCompleted: false } current)
            return current;

        var item = new AssistantMessageItem();
        InsertBeforeQueued(item);
        return item;
    }

    /// <summary>Mensagens na fila ficam sempre no fim, depois da resposta que ainda está chegando.</summary>
    private void InsertBeforeQueued(ConversationItem item) => Items.Insert(Items.Count - _queue.Count, item);

    private void AddTool(AgentToolCall call)
    {
        if (call.Name == ToolCaption.ToolSearch || _tools.ContainsKey(call.Id))
            return;

        var item = new ToolItem(call.Id, ToolCaption.VerbFor(call.Name), ToolCaption.TargetFor(call, _panel.Root), call.FilePath, call.ParentId is not null);
        _tools[call.Id] = item;
        InsertBeforeQueued(item);
        Activity = "Trabalhando";
        if (!ReadOnlyTools.Contains(call.Name) && !ToolCaption.IsIdeTool(call.Name))
            _mayChangeFiles.Add(call.Id);
    }

    private async Task FinishToolAsync(AgentToolFinished finished)
    {
        if (_tools.TryGetValue(finished.ToolUseId, out var item))
            item.Finish(finished.IsError, finished.Output);

        await _panel.Reviews.FinishAsync(finished.ToolUseId);
        if (_mayChangeFiles.Remove(finished.ToolUseId))
            await _panel.Editor.ReconcileWithDiskAsync();
    }

    private void ShowUsage(AgentUsage usage)
    {
        _panel.RememberUsage(Account?.Command, usage);
        if (!usage.IsBlocked)
            return;

        var limit = usage.Weekly is { Utilization: >= 1 } ? usage.Weekly : usage.Session ?? usage.Weekly;
        Problem = limit?.ResetsAt is { } at
            ? $"O limite do seu plano foi atingido; {Reset(at)}."
            : "O limite do seu plano foi atingido.";
    }

    /// <summary>
    /// Mostra os limites da conta: nos detalhes, as duas janelas; abaixo da caixa, a mais usada.
    /// Vale para todas as abas da mesma conta.
    /// </summary>
    internal void ShowLimits(AgentUsage? usage)
    {
        if (usage is null)
        {
            (Limits, UsageText, IsUsageHigh) = ([], null, false);
            return;
        }

        List<(string Name, string Short, AgentLimit Limit)> windows = [];
        if (usage.Session is { } session)
            windows.Add(("Sessão de 5 horas", "Limite de 5 h", session));
        if (usage.Weekly is { } weekly)
            windows.Add(("Semana", "Limite semanal", weekly));

        Limits = [.. windows.Select(window => new ClaudeLimitRow(
            window.Name,
            Math.Clamp(window.Limit.Utilization, 0, 1),
            ClaudeUsageText.Percent(window.Limit.Utilization),
            window.Limit.ResetsAt is { } at ? Reset(at) : null,
            window.Limit.Utilization >= ClaudeUsageText.HighLimit))];

        IsUsageHigh = usage.IsBlocked || windows.Any(window => window.Limit.Utilization >= ClaudeUsageText.HighLimit);
        if (usage.IsBlocked)
        {
            UsageText = "Limite do plano atingido";
        }
        else if (windows.Count > 0)
        {
            var busiest = windows.MaxBy(window => window.Limit.Utilization);
            var reset = busiest.Limit.ResetsAt is { } at ? $", {Reset(at)}" : string.Empty;
            UsageText = $"{busiest.Short}: {ClaudeUsageText.Percent(busiest.Limit.Utilization)} usado{reset}";
        }
    }

    private string Reset(DateTimeOffset at) => ClaudeUsageText.Reset(at, _panel.Time.LocalTimeZone, _panel.Time.GetUtcNow());

    private void EndTurn(AgentTurnFinished finished)
    {
        if (finished.Outcome == AgentTurnOutcome.Interrupted)
            InsertBeforeQueued(new NoticeItem("Interrompido por você.", isError: false));
        else if (finished.Outcome == AgentTurnOutcome.Failed)
            Problem ??= finished.Message ?? "O Claude não conseguiu terminar.";

        FinishTurn();
        if (_queue.TryDequeue(out var next))
            _ = DeliverAsync(next.Item, next.Message);
    }

    private void FinishTurn()
    {
        CancelDecisions();
        foreach (var tool in _tools.Values.Where(tool => tool.IsRunning))
            tool.Finish(isError: true, null);

        if (Items.OfType<AssistantMessageItem>().LastOrDefault() is { } text)
            text.IsCompleted = true;

        _tools.Clear();
        _mayChangeFiles.Clear();
        IsRunning = false;
        Activity = null;
        _ = _panel.Reviews.FinishAllAsync(this);
        _ = _panel.SaveAsync(this);
    }

    private void CancelDecisions()
    {
        foreach (var item in Items.OfType<DecisionItem>())
            item.Cancel();

        NeedsAttention = false;
    }

    /// <summary><c>claude-opus-5-5-20260801</c> → <c>Opus 5.5</c>.</summary>
    internal static string? ModelName(string? id)
    {
        if (id is null || !id.StartsWith("claude-", StringComparison.Ordinal))
            return id;

        var parts = id["claude-".Length..].Split('[')[0].Split('-');
        var version = string.Join('.', parts.Skip(1).TakeWhile(part => part.Length <= 2));
        return $"{char.ToUpperInvariant(parts[0][0])}{parts[0][1..]} {version}".TrimEnd();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Mensagem ao Claude não enviada: {Reason}")]
    private static partial void LogFailed(ILogger logger, string reason);
}