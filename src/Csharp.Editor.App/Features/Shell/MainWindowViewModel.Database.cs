using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Database;
using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Core.Data;

namespace Csharp.Editor.App.Features.Shell;

/// <summary>
/// Banco de dados (spec 07): painel, conexões, abas de tabela (E2) e console SQL com resultados e plano (E3), todos
/// como comandos (ADR-0009).
/// </summary>
internal sealed partial class MainWindowViewModel
{
    private static readonly HashSet<string> TableStateProperties =
    [
        nameof(TableTabViewModel.HasMore),
        nameof(TableTabViewModel.Offset),
        nameof(TableTabViewModel.IsEditingFilter),
        nameof(TableTabViewModel.IsLoading),
        nameof(TableTabViewModel.SelectedCell),
        nameof(TableTabViewModel.Section),
        nameof(TableTabViewModel.Grid),
    ];

    private TableCommands? _tableCommands;

    public DatabaseViewModel? Database { get; }

    /// <summary>Avisos flutuantes sobre a área do editor.</summary>
    public Toasts.ToastCenter Toasts { get; }

    public SqlConsoles? Consoles { get; }

    public ResultsViewModel? Results => Consoles?.Results;

    /// <summary>O arquivo ativo é um console SQL: o perfil dele.</summary>
    private ConnectionProfile? ActiveConsole => Editor.ActiveTab is { } document ? Consoles?.ProfileOf(document) : null;

    private TableTabViewModel? ActiveTable => Editor.ActiveItem as TableTabViewModel;

    private DatabaseNode? SelectedConnection => Database?.SelectedNode?.ConnectionNode;

    private void RegisterDatabaseCommands()
    {
        _commands.Register(CommandIds.ViewToggleDatabase, "Banco de dados", _ =>
        {
            ToolWindows.ToggleDatabase();
            return Task.CompletedTask;
        }, _ => IsSolutionOpen && Database is not null);

        RegisterPanel(CommandIds.DatabaseNewConnection, "Nova conexão…", database => database.NewConnectionAsync(CancellationToken.None), _ => true);
        RegisterPanel(CommandIds.DatabaseImportOraView, "Importar conexões do OraView", database => database.ImportOraViewAsync(null, CancellationToken.None), _ => true);
        RegisterPanel(CommandIds.DatabaseEditConnection, "Editar conexão…", database => database.EditConnectionAsync(null, CancellationToken.None), _ => SelectedConnection?.Profile is not null);
        RegisterPanel(CommandIds.DatabaseForgetPassword, "Esquecer a senha da conexão", database => database.ForgetPasswordAsync(null, CancellationToken.None), _ => SelectedConnection?.Profile is not null);
        RegisterPanel(CommandIds.DatabaseDeleteConnection, "Apagar conexão…", database => database.DeleteConnectionAsync(null, CancellationToken.None), _ => SelectedConnection?.Profile is not null);
        RegisterPanel(
            CommandIds.DatabaseConnect,
            "Conectar",
            async database =>
            {
                if (SelectedConnection is { } node)
                    await database.ToggleAsync(node, CancellationToken.None);
            },
            _ => SelectedConnection is { IsConnected: false, State: not ConnectionState.Connecting });
        RegisterPanel(CommandIds.DatabaseDisconnect, "Desconectar", database => database.DisconnectAsync(null, CancellationToken.None), _ => SelectedConnection is { IsConnected: true });
        RegisterPanel(CommandIds.DatabaseRefresh, "Recarregar o banco de dados", database => database.RefreshAsync(null, CancellationToken.None), _ => SelectedConnection is { IsConnected: true });
        RegisterPanel(CommandIds.DatabaseActivate, "Abrir item do banco de dados", database => database.ActivateAsync(null, CancellationToken.None), database => database.SelectedNode is not null);

        RegisterTable(CommandIds.DatabaseReloadTable, "Recarregar a tabela", table => table.ReloadAsync(), _ => true);
        RegisterTable(CommandIds.DatabaseCountRows, "Contar linhas", table => table.CountAsync(), table => table.HasData);
        RegisterTable(CommandIds.DatabaseNextPage, "Próxima página", table => table.NextPageAsync(), table => table.CanNext && !table.IsLoading);
        RegisterTable(CommandIds.DatabasePreviousPage, "Página anterior", table => table.PreviousPageAsync(), table => table.CanPrevious && !table.IsLoading);
        RegisterTable(
            CommandIds.DatabaseAddFilter,
            "Adicionar filtro",
            table =>
            {
                table.Section = table.Sections[0];
                table.StartFilter(table.SelectedCell?.Column);
                return Task.CompletedTask;
            },
            table => table.HasData && table.FilterColumns.Count > 0);
        RegisterTable(CommandIds.DatabaseClearFilters, "Limpar filtros", table => table.ClearFiltersAsync(), table => table.HasFilters);
        RegisterTable(CommandIds.DatabaseApplyFilter, "Aplicar filtro", table => table.ApplyFilterAsync(), table => table.IsEditingFilter);
        RegisterTable(
            CommandIds.DatabaseCancelFilter,
            "Cancelar filtro",
            table =>
            {
                table.CancelFilter();
                return Task.CompletedTask;
            },
            table => table.IsEditingFilter);
        RegisterTable(
            CommandIds.DatabaseFollowForeignKey,
            "Seguir a chave estrangeira",
            table => table.SelectedCell is { } cell ? table.FollowAsync(cell.Row, cell.Column) : Task.CompletedTask,
            table => table.SelectedCell is not null);
        RegisterTable(
            CommandIds.DatabaseCopyCell,
            "Copiar valor da célula",
            table => _clipboard is not null && table.SelectedCell is { } cell ? _clipboard.SetTextAsync(table.ValueText ?? table.CellText(cell.Row, cell.Column) ?? string.Empty) : Task.CompletedTask,
            table => table.SelectedCell is not null && _clipboard is not null);
    }

    private void RegisterConsoleCommands()
    {
        _commands.Register(CommandIds.ViewToggleResults, "Resultados", _ =>
        {
            ToolWindows.ToggleResults();
            return Task.CompletedTask;
        }, _ => IsSolutionOpen && Consoles is not null);

        RegisterPanel(
            CommandIds.DatabaseOpenConsole,
            "Abrir console SQL",
            async _ =>
            {
                if (SelectedConnection?.Profile is { } profile && Consoles is { } consoles)
                    await Editor.OpenAsync(await consoles.EnsureFileAsync(profile, CancellationToken.None));
            },
            _ => Consoles is not null && SelectedConnection?.Profile is not null);
        _commands.Register(CommandIds.DatabaseRunStatement, "Executar a instrução", _ => RunConsoleAsync(script: false), _ => ActiveConsole is not null && Results is { IsRunning: false });
        _commands.Register(CommandIds.DatabaseRunScript, "Executar o script", _ => RunConsoleAsync(script: true), _ => ActiveConsole is not null && Results is { IsRunning: false });
        _commands.Register(CommandIds.DatabaseExplain, "Ver o plano de execução", _ => ExplainConsoleAsync(), _ => ActiveConsole is not null);
        _commands.Register(CommandIds.DatabaseExplainInCode, "Ver o plano do SQL do código", _ => ExplainCodeAsync(), _ => ActiveCode is not null);
        _commands.Register(CommandIds.DatabaseOpenTableInCode, "Abrir a tabela do SQL do código", _ => OpenCodeTableAsync(), _ => ActiveCode is not null);
        _commands.Register(CommandIds.DatabaseCancelExecution, "Cancelar a execução", _ =>
        {
            Results?.Cancel();
            return Task.CompletedTask;
        }, _ => Results is { IsRunning: true });
        _commands.Register(CommandIds.DatabaseCommit, "Confirmar a transação (commit)", _ => Results?.CommitAsync(null, CancellationToken.None) ?? Task.CompletedTask, _ => Results is { HasPendingTransaction: true, IsRunning: false });
        _commands.Register(CommandIds.DatabaseRollback, "Desfazer a transação (rollback)", _ => Results?.RollbackAsync(null, CancellationToken.None) ?? Task.CompletedTask, _ => Results is { HasPendingTransaction: true, IsRunning: false });
        _commands.Register(CommandIds.DatabaseFetchMore, "Buscar mais linhas", _ => Results?.FetchMoreAsync(CancellationToken.None) ?? Task.CompletedTask, _ => Results is { IsRunning: false, Selected.HasMore: true });
        _commands.Register(
            CommandIds.DatabaseCopyResultCell,
            "Copiar valor da célula do resultado",
            async _ =>
            {
                if (Results is { SelectedCell: { } cell } results && _clipboard is not null)
                    await _clipboard.SetTextAsync(await results.CellValueAsync(cell.Row, cell.Column, CancellationToken.None) ?? string.Empty);
            },
            _ => Results?.SelectedCell is not null && _clipboard is not null);
    }

    /// <summary>Executa a seleção, a instrução do cursor ou o script do console ativo, salvando o arquivo antes.</summary>
    private async Task RunConsoleAsync(bool script)
    {
        if (Editor.ActiveTab is not { } document || ActiveConsole is not { } profile || Database is null || Consoles is not { } consoles)
            return;

        var statements = await SqlConsoles.StatementsAsync(document, profile.Kind, script);
        if (document.IsDirty)
            await Editor.SaveAsync(document);

        if (statements.Count == 0 || await Database.EnsureOpenAsync(profile.Id, CancellationToken.None) is not { } connection)
            return;

        ToolWindows.ShowResults();
        await consoles.RunAsync(connection, statements, CancellationToken.None);
    }

    /// <summary>Plano da seleção ou da instrução do cursor, numa aba por conexão.</summary>
    private async Task ExplainConsoleAsync()
    {
        if (Editor.ActiveTab is not { } document || ActiveConsole is not { } profile || Database is not { } database)
            return;

        var statements = await SqlConsoles.StatementsAsync(document, profile.Kind, script: false);
        if (statements.Count == 0 || await database.EnsureOpenAsync(profile.Id, CancellationToken.None) is not { } connection)
            return;

        await ExplainAsync(database, connection, statements[0]);
    }

    private async Task ExplainAsync(DatabaseViewModel database, OpenConnection connection, string sql)
    {
        var created = new PlanTabViewModel(connection);
        var tab = Editor.Show(created, existing => existing.Key == created.Key);
        tab.Start(sql);
        var plan = await database.Client.ExplainAsync(connection.ConnectionId, sql, CancellationToken.None);
        if (plan.IsFailure)
            tab.Fail(plan.Error.Message);
        else
            tab.Apply(plan.Value);
    }

    /// <summary>Documento C# ativo, onde o SQL das strings (Dapper, ADO.NET) pode virar plano ou tabela.</summary>
    private EditorDocumentViewModel? ActiveCode =>
        Database is { Profiles.Count: > 0 } && Editor.ActiveTab is { LanguageId: "csharp", Review: null } document ? document : null;

    /// <summary>O SQL da string sob o cursor e a conexão em que usá-lo, com os parâmetros na sintaxe dela.</summary>
    private async Task<(DatabaseViewModel Database, OpenConnection Connection, string Sql)?> CodeSqlAsync(string action)
    {
        if (ActiveCode is not { } document || Database is not { } database)
            return null;

        if (await SqlConsoles.CodeSqlAsync(document) is not { } found)
        {
            Editor.Notice = "Ponha o cursor numa string com SQL (SELECT, WITH, UPDATE…).";
            return null;
        }

        if (await database.ChooseForCodeAsync(action, CancellationToken.None) is not { } connection)
            return null;

        return (database, connection, CodeSql.ForDatabase(found.Text, connection.Profile.Kind));
    }

    private async Task ExplainCodeAsync()
    {
        if (await CodeSqlAsync("ver o plano") is var (database, connection, sql))
            await ExplainAsync(database, connection, sql);
    }

    /// <summary>A primeira tabela do SQL, no schema escrito ou no padrão da conexão; view e afins pelo catálogo.</summary>
    private async Task OpenCodeTableAsync()
    {
        if (await CodeSqlAsync("abrir a tabela") is not var (database, connection, sql))
            return;

        if (SqlContext.TableReferences(SqlContext.Tokenize(sql), connection.Profile.Kind).FirstOrDefault() is not { } reference)
        {
            Editor.Notice = "O SQL não cita uma tabela depois de FROM, JOIN, UPDATE ou INTO.";
            return;
        }

        var schema = reference.Owner ?? connection.Profile.DefaultSchema ?? connection.CurrentSchema;
        var found = await database.Client.SearchAsync(connection.ConnectionId, reference.Name, schema, 20, CancellationToken.None);
        var kind = found.IsSuccess && found.Value!.FirstOrDefault(item => string.Equals(item.Name, reference.Name, StringComparison.OrdinalIgnoreCase)) is { } item ? item.Kind : ObjectKind.Table;
        await OpenDatabaseObjectAsync(connection, new SchemaObject(schema, reference.Name, kind), null);
    }

    /// <summary>No menu de ações rápidas (Alt+Enter) de uma string com SQL: abrir a tabela e ver o plano.</summary>
    private async Task<IReadOnlyList<QuickCommand>> CodeQuickCommandsAsync(EditorDocumentViewModel document)
    {
        if (!ReferenceEquals(document, ActiveCode) || await SqlConsoles.CodeSqlAsync(document) is null)
            return [];

        return
        [
            new QuickCommand("Abrir a tabela do SQL", _commands.Command(CommandIds.DatabaseOpenTableInCode)),
            new QuickCommand("Ver o plano do SQL", _commands.Command(CommandIds.DatabaseExplainInCode)),
        ];
    }

    /// <summary>Antes de fechar a solução ou sair: salva os consoles e resolve as transações abertas.</summary>
    private async Task<bool> ConfirmConsolesAsync(string action)
    {
        if (Consoles is not { } consoles)
            return true;

        foreach (var document in Editor.Tabs.Where(document => document.IsDirty && consoles.ProfileOf(document) is not null).ToList())
            await Editor.SaveAsync(document);

        return await consoles.Results.ResolveAllPendingAsync(action, CancellationToken.None);
    }

    /// <summary>Fechar o console salva sem perguntar e, com transação aberta, pergunta se confirma ou desfaz.</summary>
    private async Task<bool> BeforeCloseConsoleAsync(EditorDocumentViewModel document)
    {
        if (Consoles is not { } consoles || consoles.ProfileOf(document) is not { } profile)
            return true;

        if (Database?.ConnectionOf(profile.Id) is { } connection && !await consoles.Results.ResolvePendingAsync(connection, "fechar o console", CancellationToken.None))
            return false;

        return !document.IsDirty || await Editor.SaveAsync(document);
    }

    /// <summary>
    /// O Claude e o banco (ADR-0024): o cartão do <c>db_query</c> pergunta pela conexão, e a aba ativa de uma conexão
    /// (console, tabela ou plano) vira etiqueta na caixa de mensagem.
    /// </summary>
    private void WireAgentDatabases(Database.Agent.AgentDatabases? agent)
    {
        if (agent is null || Database is not { } database)
            return;

        Claude.DatabaseQueries = agent.QueryCheck;
        void Show()
        {
            var profile = ActiveProfile();
            Claude.ShowDatabase(
                profile is { Claude: not ClaudeAccess.None } ? profile.Name : null,
                profile is null ? null : $"Conexão de banco ativa na IDE: \"{profile.Name}\" ({(profile.Kind == DatabaseKind.Oracle ? "Oracle" : "PostgreSQL")}). Use as ferramentas db_* com connection \"{profile.Name}\".");
        }

        Editor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditorWorkspaceViewModel.ActiveItem))
                Show();
        };
        Show();
    }

    private ConnectionProfile? ActiveProfile() => Editor.ActiveItem switch
    {
        TableTabViewModel table => table.Connection.Profile,
        PlanTabViewModel plan => plan.Connection.Profile,
        EditorDocumentViewModel document => Consoles?.ProfileOf(document),
        _ => null,
    };

    private void WireConsoles()
    {
        if (Consoles is not { } consoles || Database is not { } database)
            return;

        var results = consoles.Results;
        Editor.DocumentCompletion = consoles;
        Editor.QuickCommands = CodeQuickCommandsAsync;
        database.ConsoleCommand = _commands.Command(CommandIds.DatabaseOpenConsole);
        Editor.BeforeClose = BeforeCloseConsoleAsync;
        database.BeforeDisconnect = connection => results.ResolvePendingAsync(connection, "desconectar", CancellationToken.None);
        results.CancelCommand = _commands.Command(CommandIds.DatabaseCancelExecution);
        results.CommitCommand = _commands.Command(CommandIds.DatabaseCommit);
        results.RollbackCommand = _commands.Command(CommandIds.DatabaseRollback);
        results.FetchMoreCommand = _commands.Command(CommandIds.DatabaseFetchMore);
        results.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ResultsViewModel.TransactionText))
                StatusBar.TransactionText = results.TransactionText;

            _commands.RefreshAvailability();
        };
        results.Entries.CollectionChanged += (_, _) => _commands.RefreshAvailability();
    }

    private void RegisterPanel(string id, string title, Func<DatabaseViewModel, Task> execute, Func<DatabaseViewModel, bool> canExecute) =>
        _commands.Register(
            id,
            title,
            async _ =>
            {
                if (Database is null)
                    return;

                ShowDatabasePanel();
                await execute(Database);
            },
            _ => IsSolutionOpen && Database is { } database && canExecute(database));

    private void RegisterTable(string id, string title, Func<TableTabViewModel, Task> execute, Func<TableTabViewModel, bool> canExecute) =>
        _commands.Register(
            id,
            title,
            _ => ActiveTable is { } table ? execute(table) : Task.CompletedTask,
            _ => ActiveTable is { } table && canExecute(table));

    private void ShowDatabasePanel()
    {
        if (!ToolWindows.IsExplorerVisible || !ToolWindows.IsDatabaseView)
            ToolWindows.ToggleDatabase();
    }

    private void WireDatabase()
    {
        if (Database is not { } database)
            return;

        database.NewConnectionCommand = _commands.Command(CommandIds.DatabaseNewConnection);
        database.ImportCommand = _commands.Command(CommandIds.DatabaseImportOraView);
        database.RefreshCommand = _commands.Command(CommandIds.DatabaseRefresh);
        database.ConnectCommand = _commands.Command(CommandIds.DatabaseConnect);
        database.DisconnectCommand = _commands.Command(CommandIds.DatabaseDisconnect);
        database.EditCommand = _commands.Command(CommandIds.DatabaseEditConnection);
        database.DeleteCommand = _commands.Command(CommandIds.DatabaseDeleteConnection);
        database.ForgetPasswordCommand = _commands.Command(CommandIds.DatabaseForgetPassword);
        database.OpenCommand = _commands.Command(CommandIds.DatabaseActivate);
        database.OpenObject = OpenDatabaseObjectAsync;
        database.Dispatch = action => _ui.Post(action);
        database.ConnectionClosed += CloseConnectionTabs;
        database.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DatabaseViewModel.SelectedNode))
                _commands.RefreshAvailability();
        };
        _tableCommands = new TableCommands(
            _commands.Command(CommandIds.DatabaseCountRows),
            _commands.Command(CommandIds.DatabaseNextPage),
            _commands.Command(CommandIds.DatabasePreviousPage),
            _commands.Command(CommandIds.DatabaseReloadTable),
            _commands.Command(CommandIds.DatabaseAddFilter),
            _commands.Command(CommandIds.DatabaseClearFilters),
            _commands.Command(CommandIds.DatabaseApplyFilter),
            _commands.Command(CommandIds.DatabaseCancelFilter));
        Editor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditorWorkspaceViewModel.ActiveItem))
                _commands.RefreshAvailability();
        };
    }

    /// <summary>Abre o objeto numa aba, ou ativa a aba que já mostra o mesmo objeto com os mesmos filtros.</summary>
    private async Task OpenDatabaseObjectAsync(OpenConnection connection, SchemaObject target, IReadOnlyList<ColumnFilter>? filters)
    {
        if (Database is not { } database)
            return;

        var tab = new TableTabViewModel(database.Client, connection, target, filters) { Commands = _tableCommands };
        if (!ReferenceEquals(Editor.Show(tab, existing => existing.Key == tab.Key), tab))
            return;

        tab.Follow = (other, otherFilters) => OpenDatabaseObjectAsync(connection, other, otherFilters);
        tab.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is { } name && TableStateProperties.Contains(name))
                _commands.RefreshAvailability();
        };
        tab.Filters.CollectionChanged += (_, _) => _commands.RefreshAvailability();
        await tab.LoadAsync();
    }

    private void CloseConnectionTabs(OpenConnection connection)
    {
        foreach (var tab in Editor.Items.OfType<TableTabViewModel>().Where(tab => tab.Connection.ConnectionId == connection.ConnectionId).ToList())
            _ = Editor.CloseItemAsync(tab);

        foreach (var plan in Editor.Items.OfType<PlanTabViewModel>().Where(plan => plan.Connection.ConnectionId == connection.ConnectionId).ToList())
            _ = Editor.CloseItemAsync(plan);
    }
}