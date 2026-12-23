using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Csharp.Editor.App.Features.Toasts;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;
using Csharp.Editor.Protocol.Data;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.App.Features.Database;

/// <summary>
/// Visão Banco de dados da barra lateral: conexões salvas e, abertas, a árvore schema → tipo → objeto,
/// carregada sob demanda. Abrir um objeto vira uma aba no workspace (ADR-0022).
/// </summary>
internal sealed partial class DatabaseViewModel : ObservableObject
{
    private const string ImportTitle = "Importar do OraView";

    private readonly IDataClient _client;
    private readonly IConnectionStore _store;
    private readonly IDatabaseDialogs _dialogs;
    private readonly IDialogService? _confirm;
    private readonly ILogger<DatabaseViewModel> _logger;
    private readonly List<DatabaseNode> _roots = [];
    private ConnectionList _list = ConnectionList.Empty;

    public DatabaseViewModel(
        IDataClient client,
        IConnectionStore store,
        IDatabaseDialogs dialogs,
        IDialogService? confirm = null,
        ToastCenter? toasts = null,
        ILogger<DatabaseViewModel>? logger = null)
    {
        _client = client;
        _store = store;
        _dialogs = dialogs;
        _confirm = confirm;
        Toasts = toasts ?? new ToastCenter();
        _logger = logger ?? NullLogger<DatabaseViewModel>.Instance;
        if (client is DataServerClient server)
            server.Restarted += () => Dispatch(OnServerRestarted);
    }

    public IDataClient Client => _client;

    /// <summary>Uma conexão fechou (desconectar, apagar, servidor reiniciado): as abas dela precisam fechar.</summary>
    public event Action<OpenConnection>? ConnectionClosed;

    /// <summary>Nós visíveis, na ordem da árvore.</summary>
    public ObservableCollection<DatabaseNode> Nodes { get; } = [];

    public IReadOnlyList<ConnectionProfile> Profiles => _list.Profiles;

    /// <summary>Connection strings dos <c>appsettings*.json</c> da solução que ainda não viraram conexão.</summary>
    public ObservableCollection<FoundConnection> Found { get; } = [];

    public bool HasFound => Found.Count > 0;

    private IReadOnlyList<FoundConnection> _foundInSolution = [];

    /// <summary>Procura as connection strings da solução aberta; nulo limpa a lista ao fechar a solução.</summary>
    public async Task FindInSolutionAsync(string? root, CancellationToken cancellationToken)
    {
        _foundInSolution = root is null ? [] : await SolutionConnections.FindAsync(root, cancellationToken);
        ShowFound();
    }

    private void SetList(ConnectionList list)
    {
        _list = list;
        ShowFound();
    }

    private void ShowFound()
    {
        Found.Clear();
        foreach (var found in _foundInSolution.Where(found => !_list.Profiles.Any(found.Matches)))
            Found.Add(found);

        OnPropertyChanged(nameof(HasFound));
    }

    /// <summary>Abre o diálogo de nova conexão preenchido; a senha da connection string vai para o cofre ao salvar.</summary>
    [RelayCommand]
    public async Task CreateFromFoundAsync(FoundConnection? found)
    {
        if (found is null)
            return;

        var editor = new ConnectionEditorViewModel(_client) { Name = found.Name };
        editor.Paste(found.Value);
        if (await _dialogs.EditConnectionAsync(editor))
            await SaveAsync(editor, CancellationToken.None);
    }

    [ObservableProperty]
    public partial DatabaseNode? SelectedNode { get; set; }

    /// <summary>Onde saem os erros e avisos do painel: flutuantes, nunca no meio da árvore.</summary>
    public ToastCenter Toasts { get; }

    private static string ConnectTitle(string name) => $"{name}: não foi possível conectar";

    private void WarnVault() =>
        Toasts.Warning("Senha não guardada", "O cofre do sistema não guardou a senha; ela vale até fechar a IDE.");

    public bool IsEmpty => _roots.Count == 0;

    /// <summary>Filtro de nome dos objetos já carregados (sem ir ao banco).</summary>
    [ObservableProperty]
    public partial string Filter { get; set; } = string.Empty;

    partial void OnFilterChanged(string value) => Rebuild();

    /// <summary>Abre um objeto como aba; ligado pela janela (o workspace é dela).</summary>
    public Func<OpenConnection, SchemaObject, IReadOnlyList<ColumnFilter>?, Task>? OpenObject { get; set; }

    // Comandos do registro (ADR-0009), ligados pela janela; os botões e o menu de contexto usam estes.
    public System.Windows.Input.ICommand? NewConnectionCommand { get; set; }

    public System.Windows.Input.ICommand? ImportCommand { get; set; }

    public System.Windows.Input.ICommand? RefreshCommand { get; set; }

    public System.Windows.Input.ICommand? ConnectCommand { get; set; }

    public System.Windows.Input.ICommand? DisconnectCommand { get; set; }

    public System.Windows.Input.ICommand? EditCommand { get; set; }

    public System.Windows.Input.ICommand? DeleteCommand { get; set; }

    public System.Windows.Input.ICommand? ForgetPasswordCommand { get; set; }

    public System.Windows.Input.ICommand? OpenCommand { get; set; }

    public System.Windows.Input.ICommand? ConsoleCommand { get; set; }

    /// <summary>Executa no fluxo da UI; os testes deixam como chamada direta.</summary>
    public Action<Action> Dispatch { get; set; } = action => action();

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        SetList(await _store.LoadAsync(cancellationToken));
        _roots.Clear();
        foreach (var profile in _list.Profiles)
            _roots.Add(ConnectionNode(profile));

        Rebuild();
    }

    private static DatabaseNode ConnectionNode(ConnectionProfile profile) =>
        new(DatabaseNodeKind.Connection, profile.Name, 0, null)
        {
            Profile = profile,
            Detail = Describe(profile),
        };

    private static string Describe(ConnectionProfile profile)
    {
        var engine = profile.Kind == DatabaseKind.Oracle ? "Oracle" : "PostgreSQL";
        var where = profile.Host.StartsWith('(') ? profile.Database : $"{profile.Host}/{profile.Database}";
        return string.IsNullOrEmpty(where) ? engine : $"{engine}, {where}";
    }

    /// <summary>Remonta a lista visível a partir das raízes e do que está aberto.</summary>
    private void Rebuild()
    {
        var selected = SelectedNode;
        Nodes.Clear();
        foreach (var root in _roots)
            Add(root);

        SelectedNode = selected is not null && Nodes.Contains(selected) ? selected : null;
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void Add(DatabaseNode node)
    {
        if (node.Kind == DatabaseNodeKind.Object && Filter.Length > 0 && !node.Name.Contains(Filter, StringComparison.OrdinalIgnoreCase))
            return;

        Nodes.Add(node);
        if (!node.IsExpanded)
            return;

        foreach (var child in node.Children)
            Add(child);
    }

    // ---- abrir e fechar nós ----

    /// <summary>Enter ou duplo clique: abre a conexão, expande o grupo ou abre o objeto numa aba.</summary>
    public async Task ActivateAsync(DatabaseNode? node, CancellationToken cancellationToken)
    {
        node ??= SelectedNode;
        if (node is null)
            return;

        if (node.Kind == DatabaseNodeKind.Object)
        {
            await OpenAsync(node, null, cancellationToken);
            return;
        }

        await ToggleAsync(node, cancellationToken);
    }

    public async Task ToggleAsync(DatabaseNode node, CancellationToken cancellationToken)
    {
        if (!node.CanExpand)
            return;

        if (node.IsExpanded)
        {
            node.IsExpanded = false;
            Rebuild();
            return;
        }

        if (!node.IsLoaded && !await LoadChildrenAsync(node, cancellationToken))
            return;

        node.IsExpanded = true;
        Rebuild();
    }

    private async Task<bool> LoadChildrenAsync(DatabaseNode node, CancellationToken cancellationToken)
    {
        switch (node.Kind)
        {
            case DatabaseNodeKind.Connection:
                if (node.Connection is { } open)
                    await LoadSchemasAsync(node, open, cancellationToken);
                else
                    await ConnectAsync(node, cancellationToken);

                return node.IsLoaded;
            case DatabaseNodeKind.Schema:
                if (node.ConnectionNode.Connection is not { } connection)
                    return false;

                node.Children.Clear();
                foreach (var kind in connection.Capabilities.ObjectKinds)
                    node.Children.Add(new DatabaseNode(DatabaseNodeKind.Group, DatabaseIcons.GroupTitle(kind), node.Depth + 1, node) { Schema = node.Schema, ObjectKind = kind });

                node.IsLoaded = true;
                return true;
            case DatabaseNodeKind.Group:
                return await LoadObjectsAsync(node, cancellationToken);
            default:
                return false;
        }
    }

    private async Task<bool> LoadObjectsAsync(DatabaseNode group, CancellationToken cancellationToken)
    {
        if (group.ConnectionNode.Connection is not { } connection || group.Schema is not { } schema)
            return false;

        group.Detail = "carregando…";
        var objects = await _client.ObjectsAsync(connection.ConnectionId, schema, group.ObjectKind, cancellationToken);
        group.Detail = null;
        group.Children.Clear();
        if (objects.IsFailure)
        {
            group.IsLoaded = false;
            group.IsExpanded = false;
            Toasts.Error($"Não foi possível listar {group.Name} de {schema}", objects.Error.Message);
            return false;
        }

        foreach (var target in objects.Value!)
        {
            group.Children.Add(new DatabaseNode(DatabaseNodeKind.Object, target.Name, group.Depth + 1, group)
            {
                Schema = target.Schema,
                ObjectKind = target.Kind,
                Target = target,
                IsInvalid = !target.IsValid,
                Detail = target.IsValid ? null : "inválido",
            });
        }

        if (objects.Value!.Count == 0)
            group.Children.Add(Message(group, "Nenhum objeto"));
        else
            group.Detail = objects.Value.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);

        group.IsLoaded = true;
        return true;
    }

    private static DatabaseNode Message(DatabaseNode parent, string text) =>
        new(DatabaseNodeKind.Message, text, parent.Depth + 1, parent) { IsDimmed = true };

    // ---- conectar ----

    /// <summary>
    /// Abre a conexão: se o servidor não tem a senha, pergunta, manda por <c>connection/unlock</c> e tenta de
    /// novo. Senha errada volta a perguntar dizendo o motivo.
    /// </summary>
    public async Task<OpenConnection?> ConnectAsync(DatabaseNode node, CancellationToken cancellationToken)
    {
        node = node.ConnectionNode;
        if (node.Connection is { } open)
            return open;

        if (node.Profile is not { } profile || node.State == ConnectionState.Connecting)
            return null;

        node.State = ConnectionState.Connecting;
        node.Detail = "conectando…";
        Toasts.Dismiss(ConnectTitle(node.Name));
        try
        {
            var result = await _client.OpenAsync(profile, cancellationToken);
            string? problem = null;
            while (result.IsFailure && result.Error.Code == DataCodes.NeedsPassword)
            {
                if (await _dialogs.AskPasswordAsync(profile, problem) is not { } answer)
                {
                    Disconnected(node);
                    return null;
                }

                var unlocked = await _client.UnlockAsync(profile.Id, answer.Password, answer.Remember, cancellationToken);
                if (unlocked.IsFailure)
                {
                    Failed(node, unlocked.Error);
                    return null;
                }

                if (answer.Remember && !unlocked.Value)
                    WarnVault();

                result = await _client.OpenAsync(profile, cancellationToken);
                problem = result.IsFailure && result.Error.Code == DataCodes.NeedsPassword ? result.Error.Message : null;
            }

            if (result.IsFailure)
            {
                Failed(node, result.Error);
                return null;
            }

            var opened = result.Value!;
            var connection = new OpenConnection(profile, opened.ConnectionId, opened.Capabilities, opened.CurrentSchema);
            node.Connection = connection;
            node.State = ConnectionState.Connected;
            node.Detail = opened.Server.Version;
            await LoadSchemasAsync(node, connection, cancellationToken);
            return connection;
        }
        catch (OperationCanceledException)
        {
            Disconnected(node);
            throw;
        }
    }

    private async Task LoadSchemasAsync(DatabaseNode node, OpenConnection connection, CancellationToken cancellationToken)
    {
        var schemas = await _client.SchemasAsync(connection.ConnectionId, cancellationToken);
        node.Children.Clear();
        if (schemas.IsFailure)
        {
            node.IsLoaded = false;
            node.IsExpanded = false;
            Toasts.Error($"{node.Name}: não foi possível ler os schemas", schemas.Error.Message);
            return;
        }

        var current = connection.Profile.DefaultSchema ?? connection.CurrentSchema;
        var ordered = schemas.Value!
            .OrderByDescending(schema => string.Equals(schema, current, StringComparison.OrdinalIgnoreCase))
            .ThenBy(schema => schema, StringComparer.OrdinalIgnoreCase);
        foreach (var schema in ordered)
        {
            var child = new DatabaseNode(DatabaseNodeKind.Schema, schema, node.Depth + 1, node)
            {
                Schema = schema,
                IsBold = string.Equals(schema, current, StringComparison.OrdinalIgnoreCase),
            };
            node.Children.Add(child);
        }

        node.IsLoaded = true;
        if (node.Children.FirstOrDefault(child => child.IsBold) is { } mine && await LoadChildrenAsync(mine, cancellationToken))
            mine.IsExpanded = true;
    }

    private void Disconnected(DatabaseNode node)
    {
        if (node.Connection is { } closed)
            ConnectionClosed?.Invoke(closed);

        node.State = ConnectionState.Disconnected;
        node.Connection = null;
        node.Detail = node.Profile is { } profile ? Describe(profile) : null;
    }

    private void Failed(DatabaseNode node, Error error)
    {
        node.State = ConnectionState.Failed;
        node.Connection = null;
        node.Detail = node.Profile is { } profile ? Describe(profile) : null;
        Toasts.Error(ConnectTitle(node.Name), error.Message);
        LogConnectFailed(_logger, node.Name, error.Code ?? error.Type.ToString());
    }

    /// <summary>Antes de fechar uma conexão (o console resolve a transação aberta); falso mantém a conexão.</summary>
    public Func<OpenConnection, Task<bool>>? BeforeDisconnect { get; set; }

    /// <summary>A conexão já aberta de um perfil, sem conectar.</summary>
    public OpenConnection? ConnectionOf(string profileId) =>
        _roots.FirstOrDefault(root => root.Profile?.Id == profileId)?.Connection;

    public Task DisconnectAsync(DatabaseNode? node, CancellationToken cancellationToken) =>
        DisconnectAsync(node, confirm: true, cancellationToken);

    private async Task DisconnectAsync(DatabaseNode? node, bool confirm, CancellationToken cancellationToken)
    {
        node = (node ?? SelectedNode)?.ConnectionNode;
        if (node?.Connection is not { } connection)
            return;

        if (confirm && BeforeDisconnect is { } before && !await before(connection))
            return;

        var closed = await _client.CloseAsync(connection.ConnectionId, cancellationToken);
        if (closed.IsFailure)
            Toasts.Error($"{node.Name}: não foi possível desconectar", closed.Error.Message);

        Disconnected(node);
        node.Children.Clear();
        node.IsLoaded = false;
        node.IsExpanded = false;
        Rebuild();
    }

    /// <summary>Recarrega o que está embaixo do nó (ou a conexão inteira), indo de novo ao banco.</summary>
    public async Task RefreshAsync(DatabaseNode? node, CancellationToken cancellationToken)
    {
        node ??= SelectedNode;
        if (node is null)
            return;

        if (node.Kind == DatabaseNodeKind.Object)
            node = node.Parent!;
        if (node.Kind == DatabaseNodeKind.Message)
            node = node.Parent!;

        if (node.Kind == DatabaseNodeKind.Connection)
        {
            if (node.Connection is { } connection)
                await LoadSchemasAsync(node, connection, cancellationToken);
        }
        else if (node.Kind == DatabaseNodeKind.Group)
        {
            await LoadObjectsAsync(node, cancellationToken);
        }

        Rebuild();
    }

    private void OnServerRestarted()
    {
        foreach (var root in _roots.Where(root => root.Connection is not null))
        {
            Disconnected(root);
            root.Children.Clear();
            root.IsLoaded = false;
            root.IsExpanded = false;
        }

        Toasts.Warning("O servidor de dados reiniciou", "Abra as conexões de novo.");
        Rebuild();
    }

    /// <summary>A conexão aberta de um perfil, abrindo se precisar (usado pelas abas e, depois, pelo console).</summary>
    public async Task<OpenConnection?> EnsureOpenAsync(string profileId, CancellationToken cancellationToken) =>
        _roots.FirstOrDefault(root => root.Profile?.Id == profileId) is { } node ? await ConnectAsync(node, cancellationToken) : null;

    /// <summary>
    /// A conexão para o SQL do código: entre as abertas, ou entre todas se nenhuma estiver aberta. Com mais de uma,
    /// pergunta; conecta se precisar (pode pedir a senha, porque foi a pessoa que pediu).
    /// </summary>
    public async Task<OpenConnection?> ChooseForCodeAsync(string action, CancellationToken cancellationToken)
    {
        var open = _list.Profiles.Where(profile => ConnectionOf(profile.Id) is not null).ToList();
        var candidates = open.Count > 0 ? open : [.. _list.Profiles];
        if (candidates.Count == 0)
        {
            Toasts.Warning("Nenhuma conexão", "Crie uma conexão no painel Banco de dados para usar o SQL do código.");
            return null;
        }

        var chosen = candidates.Count == 1 ? candidates[0] : await _dialogs.ChooseConnectionAsync(candidates, action);
        return chosen is null ? null : await EnsureOpenAsync(chosen.Id, cancellationToken);
    }

    // ---- abrir objetos ----

    public async Task OpenAsync(DatabaseNode node, IReadOnlyList<ColumnFilter>? filters, CancellationToken cancellationToken)
    {
        if (node.Target is not { } target || OpenObject is null)
            return;

        if (await ConnectAsync(node, cancellationToken) is { } connection)
            await OpenObject(connection, target, filters);
    }

    // ---- conexões salvas ----

    public async Task NewConnectionAsync(CancellationToken cancellationToken)
    {
        var editor = new ConnectionEditorViewModel(_client);
        if (await _dialogs.EditConnectionAsync(editor))
            await SaveAsync(editor, cancellationToken);
    }

    public async Task EditConnectionAsync(DatabaseNode? node, CancellationToken cancellationToken)
    {
        if ((node ?? SelectedNode)?.ConnectionNode is not { Profile: { } profile } connection)
            return;

        var editor = new ConnectionEditorViewModel(_client, profile);
        if (!await _dialogs.EditConnectionAsync(editor))
            return;

        if (connection.Connection is not null)
            await DisconnectAsync(connection, cancellationToken);

        await SaveAsync(editor, cancellationToken);
    }

    private async Task SaveAsync(ConnectionEditorViewModel editor, CancellationToken cancellationToken)
    {
        var built = editor.Build();
        if (built.IsFailure)
        {
            Toasts.Error("Conexão não salva", built.Error.Message);
            return;
        }

        var profile = built.Value!;
        if (editor.Password.Length > 0)
        {
            var unlocked = await _client.UnlockAsync(profile.Id, editor.Password, editor.Remember, cancellationToken);
            if (unlocked.IsFailure)
                Toasts.Error("Não foi possível usar a senha", unlocked.Error.Message);
            else if (editor.Remember && !unlocked.Value)
                WarnVault();
        }

        SetList(_list.Save(profile));
        await _store.SaveAsync(_list, cancellationToken);
        var index = _roots.FindIndex(root => root.Profile?.Id == profile.Id);
        var node = ConnectionNode(profile);
        if (index >= 0)
            _roots[index] = node;
        else
            _roots.Add(node);

        Rebuild();
        SelectedNode = node;
    }

    public async Task DeleteConnectionAsync(DatabaseNode? node, CancellationToken cancellationToken)
    {
        if ((node ?? SelectedNode)?.ConnectionNode is not { Profile: { } profile } connection)
            return;

        if (_confirm is not null && !await _confirm.ConfirmAsync(
            "Apagar conexão",
            $"Apagar a conexão {profile.Name}?",
            "A senha guardada no cofre do sistema também é apagada.",
            "Apagar"))
        {
            return;
        }

        if (connection.Connection is not null)
        {
            await DisconnectAsync(connection, cancellationToken);
            if (connection.Connection is not null)
                return;
        }

        var forgotten = await _client.ForgetAsync(profile.Id, cancellationToken);
        if (forgotten.IsFailure)
            Toasts.Error("Não foi possível esquecer a senha", forgotten.Error.Message);

        SetList(_list.Remove(profile.Id));
        await _store.SaveAsync(_list, cancellationToken);
        _roots.Remove(connection);
        Rebuild();
    }

    /// <summary>Esquece a senha (memória e cofre): a próxima conexão pergunta de novo.</summary>
    public async Task ForgetPasswordAsync(DatabaseNode? node, CancellationToken cancellationToken)
    {
        if ((node ?? SelectedNode)?.ConnectionNode is not { Profile: { } profile })
            return;

        var forgotten = await _client.ForgetAsync(profile.Id, cancellationToken);
        if (forgotten.IsFailure)
            Toasts.Error("Não foi possível esquecer a senha", forgotten.Error.Message);
        else
            Toasts.Info($"Senha de {profile.Name} esquecida");
    }

    /// <summary>Traz os perfis do OraView que ainda não existem aqui. Só perfis: a senha é pedida ao conectar.</summary>
    public async Task<int> ImportOraViewAsync(string? path, CancellationToken cancellationToken)
    {
        path ??= OraViewProfiles.Locate();
        if (path is null)
        {
            Toasts.Warning(ImportTitle, "Não encontrei as conexões do OraView neste computador.");
            return 0;
        }

        IReadOnlyList<ConnectionProfile> found;
        try
        {
            found = await OraViewProfiles.ReadAsync(path, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            LogImportFailed(_logger, path, exception);
            Toasts.Error(ImportTitle, "Não consegui ler as conexões do OraView.");
            return 0;
        }

        var added = found.Where(profile => _list.Profiles.All(existing => existing.Id != profile.Id)).ToList();
        foreach (var profile in added)
        {
            SetList(_list.Save(profile));
            _roots.Add(ConnectionNode(profile));
        }

        if (added.Count > 0)
            await _store.SaveAsync(_list, cancellationToken);

        Toasts.Info(ImportTitle, added.Count switch
        {
            0 when found.Count > 0 => "As conexões do OraView já estão aqui.",
            0 => "O OraView não tem conexões salvas.",
            1 => "1 conexão importada do OraView. A senha é pedida na primeira vez que conectar.",
            _ => $"{added.Count} conexões importadas do OraView. A senha é pedida na primeira vez que conectar.",
        });
        Rebuild();
        return added.Count;
    }

    /// <summary>
    /// Ao fechar a solução ou a IDE, depois da confirmação: fecha as conexões abertas sem perguntar de novo (o servidor
    /// desfaz o que estiver pendente).
    /// </summary>
    public async Task CloseAllAsync(CancellationToken cancellationToken)
    {
        foreach (var root in _roots.Where(root => root.Connection is not null).ToList())
            await DisconnectAsync(root, confirm: false, cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Conexão {Name} não abriu ({Code})")]
    private static partial void LogConnectFailed(ILogger logger, string name, string code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falha ao ler as conexões do OraView em {Path}")]
    private static partial void LogImportFailed(ILogger logger, string path, Exception exception);
}