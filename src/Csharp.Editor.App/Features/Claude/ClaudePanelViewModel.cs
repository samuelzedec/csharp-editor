using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Text;
using System.Windows.Input;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Agent;
using Csharp.Editor.Core.Diagnostics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.App.Features.Claude;

/// <summary>
/// Painel do Claude: a conversa, os pedidos de aprovação e o contexto do editor. Os eventos chegam do
/// processo em outra thread e entram em lote na UI thread; todo o resto roda nela.
/// </summary>
internal sealed partial class ClaudePanelViewModel : ObservableObject
{
    private static readonly HashSet<string> ReadOnlyTools = new(StringComparer.Ordinal) { "Read", "Grep", "Glob", "LS", "WebFetch", "WebSearch", "TodoWrite" };

    private readonly IAgentSessionFactory _sessions;
    private readonly IAgentAccounts _accountFinder;
    private readonly EditorWorkspaceViewModel _editor;
    private readonly IUiDispatcher _ui;
    private readonly IClaudeStore _store;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Lock _inboxGate = new();
    private readonly HashSet<string> _allowedForSession = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ToolItem> _tools = new(StringComparer.Ordinal);
    private readonly Queue<(UserMessageItem Item, string Message)> _queue = new();
    private readonly HashSet<string> _mayChangeFiles = new(StringComparer.Ordinal);
    private List<AgentEvent> _inbox = [];
    private ClaudeSolutionState _state = ClaudeSolutionState.Empty;
    private IAgentSession? _session;

    /// <summary>Conta em que a conversa da tela foi feita; o seletor já pode estar em outra.</summary>
    private string? _conversationAccount;
    private IReadOnlyList<string> _extraCommands = [];
    private Task? _accountsLoaded;
    private bool _selectingAccount;
    private EditorDocumentViewModel? _observedTab;
    private string? _root;
    private string? _sessionId;
    private bool _isStarted;
    private bool _apiKeyWarned;
    private bool _isResetting;
    private int _generation;

    public ClaudePanelViewModel(
        IAgentSessionFactory sessions,
        IAgentAccounts accounts,
        EditorWorkspaceViewModel editor,
        IUiDispatcher ui,
        IClaudeStore store,
        TimeProvider? time = null,
        ILogger<ClaudePanelViewModel>? logger = null)
    {
        (_sessions, _accountFinder, _editor, _ui, _store) = (sessions, accounts, editor, ui, store);
        _time = time ?? TimeProvider.System;
        _logger = logger ?? NullLogger<ClaudePanelViewModel>.Instance;
        Reviews = new EditReviewQueue(editor);
        Reviews.PropertyChanged += (_, _) => AvailabilityChanged?.Invoke();
        Items.CollectionChanged += OnItemsChanged;
        editor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditorWorkspaceViewModel.ActiveTab))
                ObserveActiveTab();
        };
    }

    public ObservableCollection<ConversationItem> Items { get; } = [];

    /// <summary>Contas do Claude encontradas na máquina (ADR-0017).</summary>
    public ObservableCollection<ClaudeAccountOption> Accounts { get; } = [];

    /// <summary>Conta das próximas mensagens. Trocar numa conversa já começada abre outra conversa.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccountChoice))]
    public partial ClaudeAccountOption? Account { get; set; }

    /// <summary>O seletor de conta só aparece quando há mais de uma.</summary>
    public bool HasAccountChoice => Accounts.Count > 1;

    public EditReviewQueue Reviews { get; }

    /// <summary>Algo que muda a disponibilidade dos comandos mudou.</summary>
    public event Action? AvailabilityChanged;

    /// <summary>Pedido para a view levar o foco à caixa de mensagem.</summary>
    public event Action? FocusRequested;

    public ICommand? SendCommand { get; set; }
    public ICommand? StopCommand { get; set; }
    public ICommand? NewSessionCommand { get; set; }

    /// <summary>Abre o Claude Code no terminal integrado (botão do aviso de conta não conectada).</summary>
    public ICommand? OpenInTerminalCommand { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsTrust), nameof(Heading), nameof(IsReady))]
    public partial string? SolutionName { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsTrust), nameof(IsReady))]
    public partial bool IsTrusted { get; private set; }

    public bool NeedsTrust => SolutionName is not null && !IsTrusted;

    public bool IsReady => SolutionName is not null && IsTrusted;

    public string Heading => $"O que vamos fazer em {SolutionName}?";

    public string? Folder => _root;

    [ObservableProperty]
    public partial string Input { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConversationEmpty))]
    public partial bool IsRunning { get; private set; }

    /// <summary>O que o Claude está fazendo agora ("Pensando", "Esperando sua revisão").</summary>
    [ObservableProperty]
    public partial string? Activity { get; private set; }

    public bool IsConversationEmpty => Items.Count == 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string? Problem { get; private set; }

    public bool HasProblem => Problem is not null;

    /// <summary>O Claude Code não está conectado a uma conta: o aviso oferece abri-lo no terminal para entrar.</summary>
    [ObservableProperty]
    public partial bool NeedsLogin { get; private set; }

    partial void OnProblemChanged(string? value) => NeedsLogin = false;

    [ObservableProperty]
    public partial string? Model { get; private set; }

    [ObservableProperty]
    public partial string? UsageText { get; private set; }

    [ObservableProperty]
    public partial bool IsUsageHigh { get; private set; }

    /// <summary>Grava as edições sem mostrar o diff antes. Só para esta conversa, e só dentro da solução.</summary>
    [ObservableProperty]
    public partial bool AutoApproveEdits { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasContext))]
    public partial string? FileContext { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasContext))]
    public partial string? SelectionContext { get; private set; }

    public bool HasContext => FileContext is not null || SelectionContext is not null;

    public IReadOnlyList<SavedConversation> History => _state.Conversations;

    public bool HasHistory => History.Count > 0;

    partial void OnIsRunningChanged(bool value) => AvailabilityChanged?.Invoke();

    /// <summary>Carrega o que foi guardado da solução e mostra a última conversa. Não inicia processo nenhum.</summary>
    public async Task OpenSolutionAsync(string root, string name)
    {
        await CloseSolutionAsync();
        _root = root;
        _state = await _store.LoadAsync(root, CancellationToken.None);
        if (_root != root)
            return;

        IsTrusted = _state.IsTrusted;
        await LoadAccountsAsync();
        if (_root != root)
            return;

        SelectAccountQuietly(_state.Account);
        SolutionName = name;
        OnPropertyChanged(nameof(Folder));
        HistoryChanged();
        if (_state.Conversations is [var last, ..])
            Show(last);

        AvailabilityChanged?.Invoke();
    }

    public async Task CloseSolutionAsync()
    {
        if (_root is null)
            return;

        await SaveAsync();
        _root = null;
        SolutionName = null;
        IsTrusted = false;
        await ResetAsync();
        _state = ClaudeSolutionState.Empty;
        HistoryChanged();
    }

    [RelayCommand]
    private async Task TrustAsync()
    {
        if (_root is not { } root)
            return;

        _state = _state with { IsTrusted = true };
        IsTrusted = true;
        AvailabilityChanged?.Invoke();
        RequestFocus();
        await _store.SaveAsync(root, _state, CancellationToken.None);
    }

    public void RequestFocus() => FocusRequested?.Invoke();

    [RelayCommand]
    private void RemoveFileContext() => FileContext = null;

    [RelayCommand]
    private void RemoveSelectionContext() => SelectionContext = null;

    /// <summary>Sugestão da tela vazia: preenche a caixa para o usuário revisar antes de enviar.</summary>
    [RelayCommand]
    private void Suggest(string text)
    {
        Input = text;
        RequestFocus();
    }

    /// <summary>Link de uma resposta: arquivo abre no editor (com <c>:linha</c> ou <c>#Llinha</c>), web no navegador.</summary>
    [RelayCommand]
    private async Task OpenLinkAsync(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
        {
            OpenBrowser?.Invoke(uri);
            return;
        }

        if (_root is { } root && FileLink.Parse(url, root) is { } link)
            await _editor.OpenAsync(link.Path, link.Position);
    }

    public Action<Uri>? OpenBrowser { get; set; }

    [RelayCommand]
    private async Task OpenToolFileAsync(ToolItem item)
    {
        if (item.FilePath is { } path)
            await _editor.OpenAsync(path);
    }

    /// <summary>Envia o que está na caixa. Durante uma resposta, a mensagem espera a vez.</summary>
    public async Task SendAsync()
    {
        var text = Input.Trim();
        if (text.Length == 0 || !IsReady || _isResetting)
            return;

        Input = string.Empty;
        var (message, labels) = ComposeMessage(text);
        await SubmitAsync(text, message, labels);
    }

    /// <summary>
    /// Pede a correção de um problema do código, sem mexer no que está na caixa. Se a pasta ainda não é
    /// confiável, o pedido espera na caixa pela decisão do usuário.
    /// </summary>
    public async Task FixAsync(EditorDiagnostic problem)
    {
        if (_root is not { } root || _isResetting)
            return;

        var path = problem.Uri.ToFilePath() is { IsSuccess: true } file ? ToolCaption.Relative(file.Value, root) : problem.Uri.Value;
        var kind = problem.Severity == DiagnosticSeverity.Error ? "erro" : "aviso";
        var code = problem.Code is { Length: > 0 } value ? $" {value}" : string.Empty;
        var text = $"Corrija o {kind}{code} em {path}:{problem.Range.Start.Line + 1}: {problem.Message}";
        if (!IsReady)
        {
            ReturnToInput([text]);
            return;
        }

        await SubmitAsync(text, text, []);
    }

    private async Task SubmitAsync(string text, string message, IReadOnlyList<string> labels)
    {
        var item = new UserMessageItem(text, labels) { IsQueued = IsRunning };
        Items.Add(item);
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
        var saved = await _editor.SaveAllAsync();
        if (generation != _generation)
            return;

        if (!saved)
        {
            Fail(_editor.Notice ?? "Não foi possível salvar os arquivos abertos.", item);
            return;
        }

        if (!_isStarted)
        {
            var started = await Session().StartAsync(_root!, _sessionId, CancellationToken.None);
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
        LogFailed(_logger, reason);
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

    private void ReturnToInput(IEnumerable<string> texts) =>
        Input = string.Join("\n\n", texts.Append(Input).Where(text => text.Length > 0));

    private (string Message, IReadOnlyList<string> Labels) ComposeMessage(string text)
    {
        if (!HasContext || _observedTab is not { } tab)
            return (text, []);

        List<string> labels = [];
        var context = new StringBuilder(text).Append("\n\n<contexto_da_ide>\n");
        var path = ToolCaption.Relative(tab.FilePath, _root);
        context.Append("Arquivo aberto no editor: ").Append(path).Append('\n');
        if (SelectionContext is { } selection && tab.Selection is { } range)
        {
            labels.Add(selection);
            var start = tab.Document.GetOffset(range.Start.Line + 1, range.Start.Character + 1);
            var end = tab.Document.GetOffset(range.End.Line + 1, range.End.Character + 1);
            context.Append("Trecho selecionado (linhas ").Append(range.Start.Line + 1).Append(" a ").Append(range.End.Line + 1).Append("):\n")
                .Append(tab.Document.GetText(start, end - start)).Append('\n');
        }
        else if (FileContext is { } file)
        {
            labels.Add(file);
        }

        return (context.Append("</contexto_da_ide>").ToString(), labels);
    }

    /// <summary>Ao sair da IDE: guarda a conversa e encerra o processo.</summary>
    public async Task ShutdownAsync()
    {
        await SaveAsync();
        await DropSessionAsync();
    }

    public Task StopAsync()
    {
        Activity = "Parando";
        return _session?.InterruptAsync(CancellationToken.None) ?? Task.CompletedTask;
    }

    /// <summary>Configurações do usuário: comandos de outras contas, além das encontradas sozinhas.</summary>
    public async Task ApplyAccountsAsync(IReadOnlyList<string> extraCommands)
    {
        if (extraCommands.SequenceEqual(_extraCommands))
            return;

        _extraCommands = extraCommands;
        _accountsLoaded = null;
        if (_root is not null)
        {
            var chosen = Account?.Command;
            await LoadAccountsAsync();
            SelectAccountQuietly(chosen);
        }
    }

    /// <summary>Procura as contas uma vez (o <c>auth status</c> de cada uma leva um instante) e reaproveita depois.</summary>
    private async Task LoadAccountsAsync()
    {
        _accountsLoaded ??= FindAccountsAsync();
        await _accountsLoaded;
    }

    private async Task FindAccountsAsync()
    {
        IReadOnlyList<AgentAccount> found;
        try
        {
            found = await _accountFinder.FindAsync(_extraCommands, CancellationToken.None);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogAccountsFailed(_logger, exception);
            found = [];
        }

        _selectingAccount = true;
        try
        {
            Accounts.Clear();
            foreach (var account in found)
                Accounts.Add(new ClaudeAccountOption(account));
        }
        finally
        {
            _selectingAccount = false;
        }

        OnPropertyChanged(nameof(HasAccountChoice));
    }

    /// <summary>Escolhe a conta sem abrir conversa nova: a guardada, senão a primeira conectada.</summary>
    private void SelectAccountQuietly(string? command)
    {
        _selectingAccount = true;
        try
        {
            Account = Accounts.FirstOrDefault(account => account.Command == command)
                ?? Accounts.FirstOrDefault(account => account.IsLoggedIn)
                ?? Accounts.FirstOrDefault();
        }
        finally
        {
            _selectingAccount = false;
        }
    }

    [RelayCommand]
    private void SelectAccount(ClaudeAccountOption account) => Account = account;

    partial void OnAccountChanged(ClaudeAccountOption? oldValue, ClaudeAccountOption? newValue)
    {
        oldValue?.IsSelected = false;
        newValue?.IsSelected = true;
        if (_selectingAccount || newValue is null || oldValue?.Command == newValue.Command)
            return;

        _ = SwitchAccountAsync(newValue);
    }

    /// <summary>A conversa é da conta: com mensagens, ela vai para o histórico e a próxima começa na conta nova.</summary>
    private async Task SwitchAccountAsync(ClaudeAccountOption account)
    {
        if (Items.Count > 0 || IsRunning)
        {
            await SaveAsync();
            await ResetAsync();
        }

        await DropSessionAsync();
        if (_root is { } root)
        {
            _state = _state with { Account = account.Command };
            await _store.SaveAsync(root, _state, CancellationToken.None);
        }

        RequestFocus();
    }

    /// <summary>A sessão nasce na primeira mensagem, com a conta escolhida naquele momento.</summary>
    private IAgentSession Session()
    {
        if (_session is { } current)
            return current;

        _conversationAccount = Account?.Command;
        var session = _sessions.Create(new AgentSessionOptions(_conversationAccount), DecideAsync);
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

    public async Task NewSessionAsync()
    {
        await SaveAsync();
        await ResetAsync();
        RequestFocus();
    }

    [RelayCommand]
    private async Task ResumeAsync(SavedConversation conversation)
    {
        if (conversation.SessionId == _sessionId)
            return;

        await SaveAsync();
        await ResetAsync();
        if (conversation.Account is { } command && command != Account?.Command && Accounts.Any(account => account.Command == command))
        {
            await DropSessionAsync();
            SelectAccountQuietly(command);
        }

        Show(conversation);
        RequestFocus();
    }

    /// <summary>
    /// Limpa a conversa e encerra o processo dela. Até ele parar, nada entra nem sai: um evento atrasado
    /// apareceria na conversa seguinte.
    /// </summary>
    private async Task ResetAsync()
    {
        _generation++;
        _isResetting = true;
        try
        {
            CancelDecisions();
            _isStarted = false;
            _queue.Clear();
            _tools.Clear();
            _mayChangeFiles.Clear();
            _allowedForSession.Clear();
            Items.Clear();
            AutoApproveEdits = false;
            _apiKeyWarned = false;
            _sessionId = null;
            _conversationAccount = null;
            Problem = null;
            Activity = null;
            IsRunning = false;
            if (_session is { } session)
                await session.StopAsync(CancellationToken.None);

            await Reviews.FinishAllAsync();
        }
        finally
        {
            _isResetting = false;
        }
    }

    /// <summary>Remonta na tela uma conversa guardada; o Claude Code só a retoma no próximo envio.</summary>
    private void Show(SavedConversation conversation)
    {
        _sessionId = conversation.SessionId;
        _conversationAccount = conversation.Account;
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

    /// <summary>Guarda a conversa atual, se já houver uma.</summary>
    private async Task SaveAsync()
    {
        if (_root is not { } root || _sessionId is not { } sessionId || Items.OfType<UserMessageItem>().FirstOrDefault() is not { } first)
            return;

        var title = first.Text.ReplaceLineEndings(" ");
        var entries = Items.Select(ToEntry).OfType<SavedEntry>().ToList();
        _state = _state.With(new SavedConversation(sessionId, title.Length > 80 ? string.Concat(title.AsSpan(0, 80), "…") : title, _time.GetUtcNow(), entries, _conversationAccount ?? Account?.Command));
        HistoryChanged();
        await _store.SaveAsync(root, _state, CancellationToken.None);
    }

    private void HistoryChanged()
    {
        OnPropertyChanged(nameof(History));
        OnPropertyChanged(nameof(HasHistory));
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
        _ui.Post(async () =>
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
            if (await Reviews.ReviewAsync(request, filePath, cancellationToken) is { } reviewed)
                return reviewed;
        }

        return request switch
        {
            AgentQuestionRequest questions => await AskAsync(new QuestionsItem(questions.Questions), cancellationToken),
            AgentPlanRequest plan => await AskAsync(new PlanApprovalItem(plan.Plan), cancellationToken),
            AgentCommandRequest command => await ApproveActionAsync("Executar este comando?", command.Description, command.Command, request, cancellationToken),
            AgentToolRequest tool => await ApproveActionAsync($"Permitir {tool.ToolName}?", null, tool.Input, request, cancellationToken),
            AgentEditRequest edit => await ApproveActionAsync($"Editar {ToolCaption.Relative(edit.FilePath, _root)}?", "Não foi possível mostrar o diff no editor.", $"{edit.OldText}\n→\n{edit.NewText}", request, cancellationToken),
            AgentWriteRequest write => await ApproveActionAsync($"Gravar {ToolCaption.Relative(write.FilePath, _root)}?", "Não foi possível mostrar o diff no editor.", write.Content, request, cancellationToken),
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

    private async Task<AgentPermissionDecision> AskAsync(DecisionItem item, CancellationToken cancellationToken)
    {
        InsertBeforeQueued(item);
        Activity = "Esperando você";
        await using var registration = cancellationToken.Register(() => _ui.Post(item.Cancel));
        try
        {
            return await item.Decision;
        }
        finally
        {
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
        if (_root is not { } root)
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

        _ui.Post(Drain);
    }

    private void Drain()
    {
        List<AgentEvent> received;
        lock (_inboxGate)
            (received, _inbox) = (_inbox, []);

        if (_isResetting)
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

        var item = new ToolItem(call.Id, ToolCaption.VerbFor(call.Name), ToolCaption.TargetFor(call, _root), call.FilePath, call.ParentId is not null);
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

        await Reviews.FinishAsync(finished.ToolUseId);
        if (_mayChangeFiles.Remove(finished.ToolUseId))
            await _editor.ReconcileWithDiskAsync();
    }

    private void ShowUsage(AgentUsage usage)
    {
        IsUsageHigh = usage.IsBlocked || usage.Utilization >= 0.8;
        var reset = usage.ResetsAt is { } at ? $", renova às {TimeZoneInfo.ConvertTime(at, _time.LocalTimeZone):HH:mm}" : string.Empty;
        if (usage.IsBlocked)
        {
            UsageText = "Limite atingido";
            Problem = $"O limite do seu plano foi atingido{reset}.";
        }
        else if (usage.Utilization is { } utilization)
        {
            UsageText = $"{utilization:P0} do limite{reset}";
        }
    }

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
        _ = Reviews.FinishAllAsync();
        _ = SaveAsync();
    }

    private void CancelDecisions()
    {
        foreach (var item in Items.OfType<DecisionItem>())
            item.Cancel();
    }

    private void ObserveActiveTab()
    {
        if (_observedTab is not null)
            _observedTab.PropertyChanged -= OnTabChanged;

        _observedTab = _editor.ActiveTab;
        if (_observedTab is not null)
            _observedTab.PropertyChanged += OnTabChanged;

        FileContext = _observedTab is { IsProvisional: false } tab ? tab.Title : null;
        ShowSelection();
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorDocumentViewModel.Selection))
            ShowSelection();
    }

    private void ShowSelection() =>
        SelectionContext = _observedTab is { Selection: { } range } tab
            ? range.Start.Line == range.End.Line ? $"{tab.Title}:{range.Start.Line + 1}" : $"{tab.Title}:{range.Start.Line + 1}-{range.End.Line + 1}"
            : null;

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => OnPropertyChanged(nameof(IsConversationEmpty));

    /// <summary><c>claude-opus-5-5-20260801</c> → <c>Opus 5.5</c>.</summary>
    internal static string? ModelName(string? id)
    {
        if (id is null || !id.StartsWith("claude-", StringComparison.Ordinal))
            return id;

        var parts = id["claude-".Length..].Split('[')[0].Split('-');
        var version = string.Join('.', parts.Skip(1).TakeWhile(part => part.Length <= 2));
        return $"{char.ToUpperInvariant(parts[0][0])}{parts[0][1..]} {version}".TrimEnd();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Não foi possível procurar as contas do Claude")]
    private static partial void LogAccountsFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Mensagem ao Claude não enviada: {Reason}")]
    private static partial void LogFailed(ILogger logger, string reason);
}