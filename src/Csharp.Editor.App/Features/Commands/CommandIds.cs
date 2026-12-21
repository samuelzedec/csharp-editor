namespace Csharp.Editor.App.Features.Commands;

/// <summary>
/// Ids estáveis dos comandos (ADR-0009). São contrato com o keymap do usuário: renomear exige migração.
/// </summary>
internal static class CommandIds
{
    public const string SolutionOpen = "solution.open";
    public const string SolutionOpenFolder = "solution.openFolder";
    public const string SolutionClose = "solution.close";
    public const string SettingsOpen = "settings.open";
    public const string TerminalOpenExternal = "terminal.openExternal";
    public const string ExplorerToggleView = "explorer.toggleView";
    public const string ExplorerRevealActiveFile = "explorer.revealActiveFile";
    public const string ExplorerActivate = "explorer.activate";
    public const string WelcomeOpenSelected = "welcome.openSelected";
    public const string WelcomeRemoveRecent = "welcome.removeRecent";
    public const string EditorGoToDefinition = "editor.goToDefinition";
    public const string EditorTriggerCompletion = "editor.triggerCompletion";
    public const string EditorCloseTab = "editor.closeTab";
    public const string EditorSave = "editor.save";
    public const string ViewToggleWhitespace = "view.toggleWhitespace";
}

/// <summary>Contextos de foco em que um atalho vale (ADR-0009).</summary>
internal static class CommandContexts
{
    public const string Editor = "editorFocus";
    public const string Explorer = "explorerFocus";
    public const string Welcome = "welcome";
}