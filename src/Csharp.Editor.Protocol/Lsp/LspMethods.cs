namespace Csharp.Editor.Protocol.Lsp;

public static class LspMethods
{
    public const string Initialize = "initialize";
    public const string Initialized = "initialized";
    public const string Shutdown = "shutdown";
    public const string Exit = "exit";

    public const string LogMessage = "window/logMessage";
    public const string ShowMessage = "window/showMessage";
    public const string Progress = "$/progress";
    public const string PublishDiagnostics = "textDocument/publishDiagnostics";

    public const string DidOpen = "textDocument/didOpen";
    public const string DidChange = "textDocument/didChange";
    public const string DidSave = "textDocument/didSave";
    public const string DidClose = "textDocument/didClose";
    public const string Diagnostic = "textDocument/diagnostic";
    public const string DiagnosticRefresh = "workspace/diagnostic/refresh";
    public const string WorkspaceDiagnostic = "workspace/diagnostic";
    public const string Completion = "textDocument/completion";
    public const string CompletionResolve = "completionItem/resolve";

    /// <summary>Extensão do Roslyn (a mesma da extensão C# do VS Code): texto a inserir ao digitar <c>///</c> ou Enter num comentário.</summary>
    public const string AutoInsert = "textDocument/_vs_onAutoInsert";

    /// <summary>Comando de cliente do Roslyn com a edição de um item de completion que só se calcula ao aceitar.</summary>
    public const string CompletionComplexEditCommand = "roslyn.client.completionComplexEdit";
    public const string Hover = "textDocument/hover";
    public const string CodeLens = "textDocument/codeLens";
    public const string Definition = "textDocument/definition";
    public const string References = "textDocument/references";
    public const string Implementation = "textDocument/implementation";
    public const string WorkspaceSymbol = "workspace/symbol";
    public const string Formatting = "textDocument/formatting";
    public const string CodeAction = "textDocument/codeAction";
    public const string PrepareRename = "textDocument/prepareRename";
    public const string Rename = "textDocument/rename";
    public const string CodeActionResolve = "codeAction/resolve";
    public const string RangeFormatting = "textDocument/rangeFormatting";
}

/// <summary>
/// Mensagens fora do padrão LSP do roslyn-language-server, confirmadas nas constantes do
/// assembly <c>Microsoft.CodeAnalysis.LanguageServer</c> 5.13.0-1.26514.10 e no
/// <c>roslynProtocol.ts</c> do dotnet/vscode-csharp.
/// </summary>
public static class RoslynMethods
{
    public const string OpenSolution = "solution/open";
    public const string OpenProject = "project/open";
    public const string ProjectInitializationComplete = "workspace/projectInitializationComplete";
    public const string Restore = "workspace/_roslyn_restore";
    public const string RestorableProjects = "workspace/_roslyn_restorableProjects";
    public const string ShowToast = "window/_roslyn_showToast";

    /// <summary>Comando das lentes de "executar/depurar teste" do code lens do Roslyn.</summary>
    public const string RunTestsCommand = "dotnet.test.run";
}