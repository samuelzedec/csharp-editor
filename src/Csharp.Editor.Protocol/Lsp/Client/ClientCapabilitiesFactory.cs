using Csharp.Editor.Protocol.Lsp.Messages;

namespace Csharp.Editor.Protocol.Lsp.Client;

/// <summary>
/// Capabilities que o cliente realmente implementa nesta fase. Anunciar algo que não suportamos
/// faz o servidor mandar requests que ficariam sem resposta.
/// </summary>
public static class ClientCapabilitiesFactory
{
    public static ClientCapabilities Create() => new()
    {
        General = new GeneralClientCapabilities { PositionEncodings = ["utf-16"] },
        Window = new WindowClientCapabilities { WorkDoneProgress = true },
        Workspace = new WorkspaceClientCapabilities
        {
            ApplyEdit = true,
            WorkspaceEdit = new WorkspaceEditCapabilities
            {
                DocumentChanges = true,
                ResourceOperations = ["create", "rename", "delete"],
                FailureHandling = "abort",
            },
            Configuration = true,
            WorkspaceFolders = true,
            DidChangeConfiguration = new DidChangeConfigurationCapabilities { DynamicRegistration = false },
            DidChangeWatchedFiles = new DidChangeWatchedFilesCapabilities { DynamicRegistration = true, RelativePatternSupport = true },
            Diagnostics = new RefreshCapabilities { RefreshSupport = true },
            Symbol = new WorkspaceSymbolCapabilities { DynamicRegistration = false },
        },
        TextDocument = new TextDocumentClientCapabilities
        {
            Synchronization = new SynchronizationCapabilities { DynamicRegistration = false, DidSave = true, WillSave = false, WillSaveWaitUntil = false },
            Completion = new CompletionCapabilities
            {
                DynamicRegistration = false,
                ContextSupport = true,
                CompletionItemKind = new CompletionItemKindCapabilities { ValueSet = [.. Enumerable.Range(1, 25)] },
                CompletionItem = new CompletionItemCapabilities
                {
                    SnippetSupport = false,
                    CommitCharactersSupport = false,
                    DocumentationFormat = ["plaintext", "markdown"],
                    DeprecatedSupport = true,
                    InsertReplaceSupport = false,
                    LabelDetailsSupport = false,
                    ResolveSupport = new ResolveSupportCapabilities { Properties = ["documentation", "detail"] },
                },
                CompletionList = new CompletionListCapabilities { ItemDefaults = ["commitCharacters", "editRange", "insertTextFormat", "data"] },
            },
            Hover = new HoverCapabilities { DynamicRegistration = false, ContentFormat = ["markdown", "plaintext"] },
            Definition = new DefinitionCapabilities { DynamicRegistration = false, LinkSupport = false },
            Implementation = new DefinitionCapabilities { DynamicRegistration = false, LinkSupport = false },
            References = new ReferencesCapabilities { DynamicRegistration = false },
            Formatting = new FormattingCapabilities { DynamicRegistration = false },
            Rename = new RenameCapabilities { DynamicRegistration = false, PrepareSupport = true },
            CodeAction = new CodeActionCapabilities
            {
                DynamicRegistration = false,
                CodeActionLiteralSupport = new CodeActionLiteralSupport
                {
                    CodeActionKind = new CodeActionKindValueSet { ValueSet = ["", "quickfix", "refactor", "refactor.extract", "refactor.inline", "refactor.rewrite", "source", "source.organizeImports"] },
                },
                IsPreferredSupport = true,
                DisabledSupport = true,
                DataSupport = true,
                ResolveSupport = new ResolveSupportCapabilities { Properties = ["edit"] },
            },
            RangeFormatting = new FormattingCapabilities { DynamicRegistration = false },
            PublishDiagnostics = new PublishDiagnosticsCapabilities { RelatedInformation = false, VersionSupport = true },
            Diagnostic = new DiagnosticCapabilities { DynamicRegistration = true, RelatedDocumentSupport = false },
        },
    };
}