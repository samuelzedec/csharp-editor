using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Database;
using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Core.Data;

namespace Csharp.Editor.App.Features.Shell;

/// <summary>Banco de dados (spec 07, E2): painel, conexões e abas de tabela, todos como comandos (ADR-0009).</summary>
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

        RegisterTable(CommandIds.DatabaseReloadTable, "Recarregar a tabela", table => table.ReloadAsync(), table => table.HasData);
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
    }
}