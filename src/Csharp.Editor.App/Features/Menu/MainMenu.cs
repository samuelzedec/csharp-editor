using Csharp.Editor.App.Features.Commands;

namespace Csharp.Editor.App.Features.Menu;

/// <summary>Nó da barra de menus: só referencia comandos pelo id; título e atalho vêm do registro e do keymap.</summary>
internal abstract record MenuNode;

internal sealed record MenuCommand(string CommandId) : MenuNode;

internal sealed record MenuSeparator : MenuNode
{
    public static readonly MenuSeparator Instance = new();
}

/// <summary>Submenu preenchido na hora com os recentes (Arquivo → Recentes).</summary>
internal sealed record MenuRecents : MenuNode
{
    public static readonly MenuRecents Instance = new();
}

internal sealed record MenuGroup(string Title, IReadOnlyList<MenuNode> Items) : MenuNode;

/// <summary>
/// Estrutura da barra de menus (Fase 1A, E1). No macOS o grupo "App" vira o menu do aplicativo; nos
/// demais, Configurações e Sair vão para Arquivo. Itens de etapas futuras entram junto com o comando.
/// </summary>
internal static class MainMenu
{
    /// <summary>
    /// Comandos que não precisam de menu nem atalho porque têm outro ponto de acesso na própria tela.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> ReachableElsewhere = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [CommandIds.WelcomeRemoveRecent] = "botão de remover em cada recente da tela inicial",
        [CommandIds.MarkdownSetMode] = "botões Editor, Dividido e Pré-visualização no canto da aba Markdown",
        [CommandIds.TerminalOpenLink] = "Mod+clique num link da saída do terminal",
        [CommandIds.TerminalSelect] = "clique no nome do terminal na barra de abas",
        [CommandIds.RunSelectTab] = "clique no nome da aba do painel Executar",
        [CommandIds.RunCloseTab] = "botão × da aba do painel Executar",
        [CommandIds.DebugRemoveBreakpoint] = "popup do breakpoint na margem e botão × na lista de breakpoints do painel Depurar",
        [CommandIds.DebugAddWatch] = "Enter ou botão + na caixa de expressão do painel Depurar",
        [CommandIds.DebugRemoveWatch] = "botão × de cada expressão observada no painel Depurar",
        [CommandIds.TestsDebugMarker] = "menu Executar do marcador de teste na margem do editor",
        [CommandIds.DebugGoTo] = "clique no local da exceção ou de um breakpoint no painel Depurar",
        [CommandIds.TestsOpenLocation] = "clique numa linha do stack trace no detalhe do painel Testes",
        [CommandIds.TestsRunMarker] = "menu Executar do ícone de teste na margem do editor",
        [CommandIds.SideBarResetOrder] = "menu de contexto da barra lateral",
    };

    public static IReadOnlyList<MenuGroup> Build(bool isMacOS)
    {
        static MenuCommand Item(string id) => new(id);
        var separator = MenuSeparator.Instance;

        List<MenuNode> file =
        [
            Item(CommandIds.ExplorerNewFile),
            Item(CommandIds.ExplorerNewFolder),
            separator,
            Item(CommandIds.SolutionOpen),
            Item(CommandIds.SolutionOpenFolder),
            new MenuGroup("Recentes", [MenuRecents.Instance]),
            separator,
            Item(CommandIds.SolutionClose),
            separator,
            Item(CommandIds.EditorSave),
            Item(CommandIds.EditorSaveAll),
            Item(CommandIds.EditorCloseTab),
        ];

        if (!isMacOS)
            file.AddRange([separator, Item(CommandIds.SettingsOpen), Item(CommandIds.KeymapOpenUserFile), Item(CommandIds.KeymapImport), separator, Item(CommandIds.AppQuit)]);

        List<MenuGroup> groups = [];
        if (isMacOS)
            groups.Add(new MenuGroup("App", [Item(CommandIds.AppAbout), separator, Item(CommandIds.SettingsOpen), Item(CommandIds.KeymapOpenUserFile), Item(CommandIds.KeymapImport), separator, Item(CommandIds.AppQuit)]));

        groups.AddRange(
        [
            new MenuGroup("Arquivo", file),
            new MenuGroup("Editar",
            [
                Item(CommandIds.EditUndo),
                Item(CommandIds.EditRedo),
                separator,
                Item(CommandIds.EditCut),
                Item(CommandIds.EditCopy),
                Item(CommandIds.EditPaste),
                separator,
                Item(CommandIds.EditorToggleComment),
            ]),
            new MenuGroup("Código",
            [
                Item(CommandIds.EditorTriggerCompletion),
                Item(CommandIds.EditorGoToDefinition),
                Item(CommandIds.CodeQuickActions),
                Item(CommandIds.CodeRename),
                separator,
                Item(CommandIds.CodeFormatDocument),
                Item(CommandIds.CodeFormatSelection),
            ]),
            new MenuGroup("Navegar",
            [
                Item(CommandIds.CommandsPalette),
                Item(CommandIds.SearchEverywhere),
                separator,
                Item(CommandIds.SearchFiles),
                Item(CommandIds.SearchSymbols),
                Item(CommandIds.FilesRecent),
            ]),
            new MenuGroup("Exibir",
            [
                Item(CommandIds.ViewToggleExplorer),
                Item(CommandIds.ViewToggleProblems),
                Item(CommandIds.ViewToggleTerminal),
                Item(CommandIds.ViewToggleTests),
                Item(CommandIds.ViewToggleRun),
                Item(CommandIds.ViewToggleDebug),
                Item(CommandIds.ViewToggleDatabase),
                Item(CommandIds.ViewToggleResults),
                separator,
                Item(CommandIds.ViewToggleWhitespace),
                Item(CommandIds.MarkdownTogglePreview),
                Item(CommandIds.ExplorerToggleView),
                Item(CommandIds.ExplorerRevealActiveFile),
            ]),
            new MenuGroup("Terminal",
            [
                Item(CommandIds.TerminalNew),
                Item(CommandIds.TerminalSplit),
                Item(CommandIds.TerminalRename),
                Item(CommandIds.TerminalRestart),
                separator,
                Item(CommandIds.TerminalClose),
            ]),
            new MenuGroup("Executar",
            [
                Item(CommandIds.RunStart),
                Item(CommandIds.RunDebug),
                Item(CommandIds.RunStop),
                Item(CommandIds.RunRerun),
                separator,
                Item(CommandIds.DebugContinue),
                Item(CommandIds.DebugStepOver),
                Item(CommandIds.DebugStepInto),
                Item(CommandIds.DebugStepOut),
                separator,
                Item(CommandIds.DebugToggleBreakpoint),
                Item(CommandIds.DebugRemoveAllBreakpoints),
                separator,
                Item(CommandIds.RunBuild),
                Item(CommandIds.RunBuildProject),
                separator,
                Item(CommandIds.RunSelectConfiguration),
            ]),
            new MenuGroup("Testes",
            [
                Item(CommandIds.TestsRunAll),
                Item(CommandIds.TestsRunSelected),
                Item(CommandIds.TestsDebugSelected),
                Item(CommandIds.TestsDebugAtCursor),
                Item(CommandIds.TestsRunFailed),
                Item(CommandIds.TestsRerunLast),
                Item(CommandIds.TestsRunAtCursor),
                separator,
                Item(CommandIds.TestsCancel),
            ]),
            new MenuGroup("Banco de dados",
            [
                Item(CommandIds.DatabaseNewConnection),
                Item(CommandIds.DatabaseImportOraView),
                Item(CommandIds.DatabaseEditConnection),
                Item(CommandIds.DatabaseForgetPassword),
                Item(CommandIds.DatabaseDeleteConnection),
                separator,
                Item(CommandIds.DatabaseConnect),
                Item(CommandIds.DatabaseDisconnect),
                Item(CommandIds.DatabaseRefresh),
                separator,
                Item(CommandIds.DatabaseReloadTable),
                Item(CommandIds.DatabaseCountRows),
                Item(CommandIds.DatabaseAddFilter),
                Item(CommandIds.DatabaseClearFilters),
                Item(CommandIds.DatabasePreviousPage),
                Item(CommandIds.DatabaseNextPage),
                Item(CommandIds.DatabaseFollowForeignKey),
                Item(CommandIds.DatabaseCopyCell),
                separator,
                Item(CommandIds.DatabaseOpenConsole),
                Item(CommandIds.DatabaseRunStatement),
                Item(CommandIds.DatabaseRunScript),
                Item(CommandIds.DatabaseExplain),
                Item(CommandIds.DatabaseCancelExecution),
                Item(CommandIds.DatabaseCommit),
                Item(CommandIds.DatabaseRollback),
                Item(CommandIds.DatabaseFetchMore),
                separator,
                Item(CommandIds.DatabaseOpenTableInCode),
                Item(CommandIds.DatabaseExplainInCode),
            ]),
            new MenuGroup("Claude",
            [
                Item(CommandIds.ClaudeToggle),
                Item(CommandIds.ClaudeAskSelection),
                Item(CommandIds.ClaudeFixProblem),
                separator,
                Item(CommandIds.ClaudeNewSession),
                Item(CommandIds.ClaudeCloseConversation),
                Item(CommandIds.ClaudeNextConversation),
                Item(CommandIds.ClaudePreviousConversation),
                Item(CommandIds.ClaudeOpenInTerminal),
                Item(CommandIds.ClaudeStop),
                separator,
                Item(CommandIds.ClaudeAcceptEdit),
                Item(CommandIds.ClaudeRejectEdit),
                Item(CommandIds.ClaudeRequestChange),
            ]),
            new MenuGroup("Ferramentas", [Item(CommandIds.ToolsRestore), separator, Item(CommandIds.TerminalOpenExternal), Item(CommandIds.ExplorerReveal)]),
        ]);

        if (!isMacOS)
            groups.Add(new MenuGroup("Ajuda", [Item(CommandIds.AppAbout)]));

        return groups;
    }

    /// <summary>Todos os ids de comando referenciados pela barra de menus.</summary>
    public static IEnumerable<string> CommandIdsIn(IEnumerable<MenuNode> nodes) =>
        nodes.SelectMany(node => node switch
        {
            MenuCommand command => [command.CommandId],
            MenuGroup group => CommandIdsIn(group.Items),
            MenuRecents => [CommandIds.SolutionOpenRecent],
            _ => [],
        });
}