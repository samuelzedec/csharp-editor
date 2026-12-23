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
/// Painel do Claude: as conversas em abas, as contas, o histórico e o contexto do editor (ADR-0018). Cada aba
/// é uma <see cref="ClaudeConversationViewModel"/>; as edições de todas passam pela mesma fila no editor.
/// </summary>
internal sealed partial class ClaudePanelViewModel : ObservableObject
{
    private readonly IAgentAccounts _accountFinder;
    private readonly IClaudeStore _store;
    private ClaudeSolutionState _state = ClaudeSolutionState.Empty;
    private IReadOnlyList<string> _extraCommands = [];
    private Task? _accountsLoaded;
    private readonly Dictionary<string, IReadOnlyList<AgentModel>> _models = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AgentUsage> _usage = new(StringComparer.Ordinal);
    private EditorDocumentViewModel? _observedTab;
    private string? _root;

    public ClaudePanelViewModel(
        IAgentSessionFactory sessions,
        IAgentAccounts accounts,
        EditorWorkspaceViewModel editor,
        IUiDispatcher ui,
        IClaudeStore store,
        TimeProvider? time = null,
        ILogger<ClaudePanelViewModel>? logger = null)
    {
        (Sessions, _accountFinder, Editor, Ui, _store) = (sessions, accounts, editor, ui, store);
        Time = time ?? TimeProvider.System;
        Logger = logger ?? NullLogger<ClaudePanelViewModel>.Instance;
        Reviews = new EditReviewQueue(editor);
        Reviews.PropertyChanged += (_, _) => AvailabilityChanged?.Invoke();
        Tabs.CollectionChanged += OnTabsChanged;
        editor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditorWorkspaceViewModel.ActiveTab))
                ObserveActiveTab();
        };
    }

    internal IAgentSessionFactory Sessions { get; }
    internal EditorWorkspaceViewModel Editor { get; }
    internal IUiDispatcher Ui { get; }
    internal TimeProvider Time { get; }
    internal ILogger Logger { get; }
    internal string? Root => _root;

    public EditReviewQueue Reviews { get; }

    /// <summary>Conversas abertas, na ordem das abas. Com a solução aberta, sempre há pelo menos uma.</summary>
    public ObservableCollection<ClaudeConversationViewModel> Tabs { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Account), nameof(IsRunning))]
    public partial ClaudeConversationViewModel? Active { get; private set; }

    partial void OnActiveChanged(ClaudeConversationViewModel? oldValue, ClaudeConversationViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnActiveConversationChanged;
            oldValue.IsActive = false;
        }

        if (newValue is not null)
        {
            newValue.IsActive = true;
            newValue.PropertyChanged += OnActiveConversationChanged;
        }

        MarkSelectedAccount();
        AvailabilityChanged?.Invoke();
    }

    /// <summary>Contas do Claude encontradas na máquina.</summary>
    public ObservableCollection<ClaudeAccountOption> Accounts { get; } = [];

    /// <summary>Conta da aba atual.</summary>
    public ClaudeAccountOption? Account => Active?.Account;

    /// <summary>O seletor de conta só aparece quando há mais de uma.</summary>
    public bool HasAccountChoice => Accounts.Count > 1;

    public bool IsRunning => Active?.IsRunning == true;

    /// <summary>Algo que muda a disponibilidade dos comandos mudou.</summary>
    public event Action? AvailabilityChanged;

    /// <summary>Pedido para a view levar o foco à caixa de mensagem.</summary>
    public event Action? FocusRequested;

    /// <summary>Uma escolha foi feita num seletor: a view fecha a lista aberta.</summary>
    public event Action? ChoiceMade;

    public ICommand? SendCommand { get; set; }
    public ICommand? StopCommand { get; set; }

    /// <summary>Esconde o painel; as conversas continuam abertas.</summary>
    public ICommand? CloseCommand { get; set; }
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
    [NotifyPropertyChangedFor(nameof(HasContext))]
    public partial string? FileContext { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasContext))]
    public partial string? SelectionContext { get; private set; }

    /// <summary>Conexão de banco da aba ativa (console, tabela ou plano), quando o Claude pode vê-la.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasContext))]
    public partial string? DatabaseContext { get; private set; }

    public bool HasContext => FileContext is not null || SelectionContext is not null || DatabaseContext is not null;

    /// <summary>Diz se uma conexão aceita <c>db_query</c> e o nome dela para o cartão; ligado pelo módulo de banco.</summary>
    public Func<string, DatabaseQueryCheck>? DatabaseQueries { get; set; }

    private string? _databaseDetail;

    /// <summary>A aba ativa é de uma conexão: mostra a etiqueta e manda o id junto da mensagem.</summary>
    public void ShowDatabase(string? label, string? detail) => (DatabaseContext, _databaseDetail) = (label, detail);

    public IReadOnlyList<SavedConversation> History => _state.Conversations;

    public bool HasHistory => History.Count > 0;

    /// <summary>Carrega o que foi guardado da solução e reabre as abas. Não inicia processo nenhum.</summary>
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

        SolutionName = name;
        OnPropertyChanged(nameof(Folder));
        HistoryChanged();
        RestoreTabs();
        AvailabilityChanged?.Invoke();
    }

    /// <summary>
    /// As abas da última vez, na mesma ordem. Um estado gravado antes das abas só tem o histórico: a mais
    /// recente volta, como antes.
    /// </summary>
    private void RestoreTabs()
    {
        var saved = _state.OpenTabs is { } open
            ? [.. open.Select(id => _state.Conversations.FirstOrDefault(conversation => conversation.SessionId == id)).OfType<SavedConversation>()]
            : _state.Conversations.Take(1).ToList();

        foreach (var conversation in saved)
            Tabs.Add(Restore(conversation));

        if (Tabs.Count == 0)
            Tabs.Add(NewTab());

        Active = Tabs.FirstOrDefault(tab => tab.SessionId is not null && tab.SessionId == _state.ActiveTab) ?? Tabs[^1];
    }

    private ClaudeConversationViewModel Restore(SavedConversation conversation)
    {
        var tab = new ClaudeConversationViewModel(this, AccountFor(conversation.Account) ?? DefaultAccount(), _state.Model, _state.Effort);
        tab.Show(conversation);
        return tab;
    }

    public async Task CloseSolutionAsync()
    {
        if (_root is null)
            return;

        await SaveAllAsync();
        _root = null;
        SolutionName = null;
        IsTrusted = false;
        var tabs = Tabs.ToList();
        Active = null;
        Tabs.Clear();
        foreach (var tab in tabs)
            await tab.CloseAsync();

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

    [RelayCommand]
    private void RemoveDatabaseContext() => DatabaseContext = null;

    /// <summary>Sugestão da tela vazia: preenche a caixa para o usuário revisar antes de enviar.</summary>
    [RelayCommand]
    private void Suggest(string text)
    {
        if (Active is { } tab)
            tab.Input = text;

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
            await Editor.OpenAsync(link.Path, link.Position);
    }

    public Action<Uri>? OpenBrowser { get; set; }

    [RelayCommand]
    private async Task OpenToolFileAsync(ToolItem item)
    {
        if (item.FilePath is { } path)
            await Editor.OpenAsync(path);
    }

    public Task SendAsync() => Active?.SendAsync() ?? Task.CompletedTask;

    public Task StopAsync() => Active?.StopAsync() ?? Task.CompletedTask;

    /// <summary>
    /// Pede a correção de um problema do código na aba atual, sem mexer no que está na caixa. Se a pasta
    /// ainda não é confiável, o pedido espera na caixa pela decisão do usuário.
    /// </summary>
    public async Task FixAsync(EditorDiagnostic problem)
    {
        if (_root is not { } root || Active is not { } tab)
            return;

        var path = problem.Uri.ToFilePath() is { IsSuccess: true } file ? ToolCaption.Relative(file.Value, root) : problem.Uri.Value;
        var kind = problem.Severity == DiagnosticSeverity.Error ? "erro" : "aviso";
        var code = problem.Code is { Length: > 0 } value ? $" {value}" : string.Empty;
        var text = $"Corrija o {kind}{code} em {path}:{problem.Range.Start.Line + 1}: {problem.Message}";
        if (!IsReady)
        {
            tab.ReturnToInput([text]);
            return;
        }

        await tab.AskAsync(text);
    }

    /// <summary>Mensagem com o contexto do editor que o usuário deixou nas etiquetas.</summary>
    internal (string Message, IReadOnlyList<string> Labels) ComposeMessage(string text)
    {
        var tab = _observedTab;
        if (!HasContext || (tab is null && DatabaseContext is null))
            return (text, []);

        List<string> labels = [];
        var context = new StringBuilder(text).Append("\n\n<contexto_da_ide>\n");
        if (DatabaseContext is { } database && _databaseDetail is { } detail)
        {
            labels.Add(database);
            context.Append(detail).Append('\n');
        }

        if (tab is null)
            return (context.Append("</contexto_da_ide>").ToString(), labels);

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

    /// <summary>Nome da conversa na faixa de revisão do editor; só quando há mais de uma aba.</summary>
    internal string? SourceOf(ClaudeConversationViewModel tab) => Tabs.Count > 1 ? tab.Title : null;

    /// <summary>Ao sair da IDE: guarda as conversas e encerra os processos.</summary>
    public async Task ShutdownAsync()
    {
        await SaveAllAsync();
        foreach (var tab in Tabs.ToList())
            await tab.CloseAsync();
    }

    /// <summary>Abre uma aba nova. Se a atual ainda está vazia, ela mesma serve.</summary>
    public Task NewSessionAsync()
    {
        if (_root is not null && Active is not { HasStarted: false })
            Open(NewTab());

        RequestFocus();
        return PersistAsync();
    }

    [RelayCommand]
    private void SelectTab(ClaudeConversationViewModel tab)
    {
        if (!Tabs.Contains(tab))
            return;

        Active = tab;
        RequestFocus();
        _ = PersistAsync();
    }

    public void SelectNextTab() => SelectRelative(+1);

    public void SelectPreviousTab() => SelectRelative(-1);

    private void SelectRelative(int step)
    {
        if (Active is not { } active || Tabs.Count < 2)
            return;

        SelectTab(Tabs[(Tabs.IndexOf(active) + step + Tabs.Count) % Tabs.Count]);
    }

    public Task CloseActiveTabAsync() => Active is { } tab ? CloseTabAsync(tab) : Task.CompletedTask;

    /// <summary>
    /// Fecha a aba: a conversa fica no histórico e o processo dela é encerrado. A última aba dá lugar a uma
    /// vazia.
    /// </summary>
    [RelayCommand]
    private async Task CloseTabAsync(ClaudeConversationViewModel tab)
    {
        var index = Tabs.IndexOf(tab);
        if (index < 0)
            return;

        await SaveAsync(tab);
        Tabs.RemoveAt(index);
        if (Tabs.Count == 0)
            Tabs.Add(NewTab());

        if (Active == tab)
            Active = Tabs[Math.Min(index, Tabs.Count - 1)];

        await tab.CloseAsync();
        await PersistAsync();
    }

    /// <summary>Uma conversa do histórico: se já está numa aba, vai para ela; senão abre numa aba nova.</summary>
    [RelayCommand]
    private Task ResumeAsync(SavedConversation conversation)
    {
        if (Tabs.FirstOrDefault(tab => tab.SessionId == conversation.SessionId) is { } open)
        {
            SelectTab(open);
            return Task.CompletedTask;
        }

        Open(Restore(conversation));
        RequestFocus();
        return PersistAsync();
    }

    /// <summary>Põe a aba ao lado da atual e a mostra. Uma aba atual vazia e parada é substituída.</summary>
    private void Open(ClaudeConversationViewModel tab)
    {
        if (Active is { HasStarted: false } empty && empty.Input.Length == 0)
        {
            Tabs[Tabs.IndexOf(empty)] = tab;
            Active = tab;
            _ = empty.CloseAsync();
            return;
        }

        Tabs.Insert(Active is { } active ? Tabs.IndexOf(active) + 1 : Tabs.Count, tab);
        Active = tab;
    }

    /// <summary>Configurações do usuário: comandos de outras contas, além das encontradas sozinhas.</summary>
    public async Task ApplyAccountsAsync(IReadOnlyList<string> extraCommands)
    {
        if (extraCommands.SequenceEqual(_extraCommands))
            return;

        _extraCommands = [.. extraCommands];
        _accountsLoaded = null;
        if (_root is not null)
            await LoadAccountsAsync();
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
            LogAccountsFailed(Logger, exception);
            found = [];
        }

        Accounts.Clear();
        foreach (var account in found)
            Accounts.Add(new ClaudeAccountOption(account));

        OnPropertyChanged(nameof(HasAccountChoice));
        MarkSelectedAccount();
    }

    /// <summary>Modelos que a conta oferece, como o Claude Code informou; a lista mínima até ele informar.</summary>
    internal IReadOnlyList<AgentModel> ModelsFor(string? account) =>
        _models.TryGetValue(account ?? string.Empty, out var models) && models.Count > 0 ? models : ClaudeChoices.FallbackModels;

    /// <summary>Guarda a lista da conta e atualiza os seletores de todas as abas dela.</summary>
    internal void RememberModels(string? account, IReadOnlyList<AgentModel> models)
    {
        if (models.Count == 0)
            return;

        _models[account ?? string.Empty] = models;
        foreach (var tab in Tabs.Where(tab => tab.Account?.Command == account))
            tab.RefreshChoices();
    }

    /// <summary>Último uso dos limites que o Claude Code informou para a conta.</summary>
    internal AgentUsage? UsageFor(string? account) => _usage.GetValueOrDefault(account ?? string.Empty);

    /// <summary>
    /// Os limites são da conta, não da conversa: guarda o último e mostra em todas as abas dela. Uma janela que
    /// não veio nesta atualização continua com o valor anterior.
    /// </summary>
    internal void RememberUsage(string? account, AgentUsage usage)
    {
        var key = account ?? string.Empty;
        if (_usage.TryGetValue(key, out var previous))
            usage = usage with { Session = usage.Session ?? previous.Session, Weekly = usage.Weekly ?? previous.Weekly };

        _usage[key] = usage;
        foreach (var tab in Tabs.Where(tab => tab.Account?.Command == account))
            tab.ShowLimits(usage);
    }

    /// <summary>Modelo da aba atual; vale também para as abas novas desta solução.</summary>
    [RelayCommand]
    private async Task SelectModelAsync(ClaudeChoice choice)
    {
        ChoiceMade?.Invoke();
        if (Active is not { } tab)
            return;

        _state = _state with { Model = choice.Value };
        await tab.ChooseModelAsync(choice.Value);
        RequestFocus();
        await PersistAsync();
    }

    /// <summary>Esforço da aba atual; vale também para as abas novas desta solução.</summary>
    [RelayCommand]
    private async Task SelectEffortAsync(ClaudeChoice choice)
    {
        ChoiceMade?.Invoke();
        if (Active is not { } tab)
            return;

        _state = _state with { Effort = choice.Value };
        await tab.ChooseEffortAsync(choice.Value);
        RequestFocus();
        await PersistAsync();
    }

    private ClaudeConversationViewModel NewTab(ClaudeAccountOption? account = null) =>
        new(this, account ?? DefaultAccount(), _state.Model, _state.Effort);

    /// <summary>Conta das abas novas: a última escolhida na solução, senão a primeira conectada.</summary>
    private ClaudeAccountOption? DefaultAccount() =>
        AccountFor(_state.Account)
        ?? Accounts.FirstOrDefault(account => account.IsLoggedIn)
        ?? Accounts.FirstOrDefault();

    private ClaudeAccountOption? AccountFor(string? command) =>
        command is null ? null : Accounts.FirstOrDefault(account => account.Command == command);

    /// <summary>
    /// Escolha no seletor. A aba vazia passa a usar a conta; numa conversa já começada, a conta nova abre
    /// em outra aba, e a conversa continua na dela.
    /// </summary>
    [RelayCommand]
    private async Task SelectAccountAsync(ClaudeAccountOption account)
    {
        ChoiceMade?.Invoke();
        if (_root is null || Active is not { } tab || tab.Account?.Command == account.Command)
            return;

        _state = _state with { Account = account.Command };
        if (tab.HasStarted)
            Open(NewTab(account));
        else
            await tab.UseAccountAsync(account);

        OnPropertyChanged(nameof(Account));
        MarkSelectedAccount();
        RequestFocus();
        await PersistAsync();
    }

    private void MarkSelectedAccount()
    {
        foreach (var option in Accounts)
            option.IsSelected = option.Command == Active?.Account?.Command;
    }

    /// <summary>Guarda a conversa da aba, se já houver uma, e as abas abertas.</summary>
    internal async Task SaveAsync(ClaudeConversationViewModel tab)
    {
        if (_root is null)
            return;

        if (tab.ToSaved(Time.GetUtcNow()) is { } saved)
            _state = _state.With(saved);

        await PersistAsync();
    }

    private async Task SaveAllAsync()
    {
        if (_root is null)
            return;

        foreach (var tab in Tabs)
        {
            if (tab.ToSaved(Time.GetUtcNow()) is { } saved)
                _state = _state.With(saved);
        }

        await PersistAsync();
    }

    private async Task PersistAsync()
    {
        if (_root is not { } root)
            return;

        _state = _state with
        {
            OpenTabs = [.. Tabs.Select(tab => tab.SessionId).OfType<string>()],
            ActiveTab = Active?.SessionId,
        };
        HistoryChanged();
        await _store.SaveAsync(root, _state, CancellationToken.None);
    }

    private void HistoryChanged()
    {
        OnPropertyChanged(nameof(History));
        OnPropertyChanged(nameof(HasHistory));
    }

    /// <summary>Uma aba mudou de estado: só a atual mexe nos comandos.</summary>
    internal void ConversationChanged(ClaudeConversationViewModel tab)
    {
        if (tab == Active)
            AvailabilityChanged?.Invoke();
    }

    private void OnActiveConversationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ClaudeConversationViewModel.IsRunning))
            OnPropertyChanged(nameof(IsRunning));
        else if (e.PropertyName == nameof(ClaudeConversationViewModel.Account))
            OnPropertyChanged(nameof(Account));
    }

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e) => AvailabilityChanged?.Invoke();

    private void ObserveActiveTab()
    {
        if (_observedTab is not null)
            _observedTab.PropertyChanged -= OnTabChanged;

        _observedTab = Editor.ActiveTab;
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Não foi possível procurar as contas do Claude")]
    private static partial void LogAccountsFailed(ILogger logger, Exception exception);
}