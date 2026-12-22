namespace Csharp.Editor.App.Features.Commands;

/// <summary>
/// Ids estáveis dos comandos (ADR-0009). São contrato com o keymap do usuário: renomear exige migração.
/// </summary>
internal static class CommandIds
{
    public const string AppAbout = "app.about";
    public const string AppQuit = "app.quit";
    public const string SolutionOpen = "solution.open";
    public const string SolutionOpenRecent = "solution.openRecent";
    public const string SolutionOpenFolder = "solution.openFolder";
    public const string SolutionClose = "solution.close";
    public const string SettingsOpen = "settings.open";
    public const string KeymapOpenUserFile = "keymap.openUserFile";
    public const string KeymapImport = "keymap.import";
    public const string CommandsPalette = "commands.palette";
    public const string SearchEverywhere = "search.everywhere";
    public const string SearchFiles = "search.files";
    public const string SearchSymbols = "search.symbols";
    public const string FilesRecent = "files.recent";
    public const string QuickPickNext = "quickPick.next";
    public const string QuickPickPrevious = "quickPick.previous";
    public const string QuickPickAccept = "quickPick.accept";
    public const string QuickPickClose = "quickPick.close";
    public const string QuickPickNextTab = "quickPick.nextTab";
    public const string QuickPickPreviousTab = "quickPick.previousTab";
    public const string TerminalOpenExternal = "terminal.openExternal";
    public const string TerminalCopy = "terminal.copy";
    public const string TerminalPaste = "terminal.paste";
    public const string TerminalRestart = "terminal.restart";
    public const string TerminalNew = "terminal.new";
    public const string TerminalOpenLink = "terminal.openLink";
    public const string TerminalSplit = "terminal.split";
    public const string TerminalClose = "terminal.close";
    public const string TerminalSelect = "terminal.select";
    public const string TerminalRename = "terminal.rename";
    public const string TerminalRenameConfirm = "terminal.renameConfirm";
    public const string TerminalRenameCancel = "terminal.renameCancel";
    public const string ExplorerToggleView = "explorer.toggleView";
    public const string ExplorerRevealActiveFile = "explorer.revealActiveFile";
    public const string ExplorerActivate = "explorer.activate";
    public const string ExplorerNewFile = "explorer.newFile";
    public const string ExplorerNewFolder = "explorer.newFolder";
    public const string ExplorerRename = "explorer.rename";
    public const string ExplorerTrash = "explorer.moveToTrash";
    public const string ExplorerCopyPath = "explorer.copyPath";
    public const string ExplorerCopyRelativePath = "explorer.copyRelativePath";
    public const string ExplorerReveal = "explorer.revealInFileManager";
    public const string ExplorerEditConfirm = "explorer.editConfirm";
    public const string ExplorerEditCancel = "explorer.editCancel";
    public const string WelcomeOpenSelected = "welcome.openSelected";
    public const string WelcomeRemoveRecent = "welcome.removeRecent";
    public const string EditorGoToDefinition = "editor.goToDefinition";
    public const string EditorTriggerCompletion = "editor.triggerCompletion";
    public const string EditorCloseTab = "editor.closeTab";
    public const string EditorSave = "editor.save";
    public const string EditorSaveAll = "editor.saveAll";
    public const string EditorToggleComment = "editor.toggleComment";
    public const string CodeFormatDocument = "code.formatDocument";
    public const string CodeQuickActions = "code.quickActions";
    public const string CodeRename = "code.rename";
    public const string ToolsRestore = "tools.restore";
    public const string MarkdownTogglePreview = "markdown.togglePreview";
    public const string MarkdownSetMode = "markdown.setMode";
    public const string RenameConfirm = "rename.confirm";
    public const string RenameCancel = "rename.cancel";
    public const string CodeFormatSelection = "code.formatSelection";
    public const string EditUndo = "edit.undo";
    public const string EditRedo = "edit.redo";
    public const string EditCut = "edit.cut";
    public const string EditCopy = "edit.copy";
    public const string EditPaste = "edit.paste";
    public const string ViewToggleWhitespace = "view.toggleWhitespace";
    public const string ViewToggleExplorer = "view.toggleExplorer";
    public const string ViewToggleProblems = "view.toggleProblems";
    public const string ViewToggleTerminal = "view.toggleTerminal";
    public const string ViewToggleTests = "view.toggleTests";
    public const string TestsRunAll = "tests.runAll";
    public const string TestsRunSelected = "tests.runSelected";
    public const string TestsRunFailed = "tests.runFailed";
    public const string TestsRerunLast = "tests.rerunLast";
    public const string TestsCancel = "tests.cancel";
    public const string TestsOpenLocation = "tests.openLocation";
    public const string TestsRunAtCursor = "tests.runAtCursor";
    public const string TestsRunMarker = "tests.runMarker";
    public const string ClaudeToggle = "claude.toggle";
    public const string ClaudeAskSelection = "claude.askSelection";
    public const string ClaudeFixProblem = "claude.fixProblem";
    public const string ClaudeSend = "claude.send";
    public const string ClaudeStop = "claude.stop";
    public const string ClaudeNewSession = "claude.newSession";
    public const string ClaudeCloseConversation = "claude.closeConversation";
    public const string ClaudeNextConversation = "claude.nextConversation";
    public const string ClaudePreviousConversation = "claude.previousConversation";
    public const string ClaudeOpenInTerminal = "claude.openInTerminal";
    public const string ClaudeAcceptEdit = "claude.acceptEdit";
    public const string ClaudeRejectEdit = "claude.rejectEdit";
    public const string ClaudeRequestChange = "claude.requestChange";
}

/// <summary>Contextos de foco em que um atalho vale (ADR-0009).</summary>
internal static class CommandContexts
{
    public const string Editor = "editorFocus";
    public const string Rename = "renameFocus";
    public const string Explorer = "explorerFocus";
    public const string ExplorerEdit = "explorerEditFocus";
    public const string Welcome = "welcome";
    public const string Terminal = "terminalFocus";
    public const string TerminalRename = "terminalRenameFocus";
    public const string ClaudeInput = "claudeInput";
    public const string ReviewComment = "reviewComment";
    public const string Tests = "testsFocus";

    public const string QuickPick = "quickPick";
}