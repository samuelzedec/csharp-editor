using System.Text.Json;

namespace Csharp.Editor.Protocol.Lsp.Messages;

public sealed class InitializeParams
{
    public int? ProcessId { get; init; }
    public ClientInfo? ClientInfo { get; init; }
    public string? Locale { get; init; }
    public string? RootUri { get; init; }
    public IReadOnlyList<WorkspaceFolder>? WorkspaceFolders { get; init; }
    public required ClientCapabilities Capabilities { get; init; }
    public InitializationOptions? InitializationOptions { get; init; }
    public string? Trace { get; init; }
}

public sealed class ClientInfo
{
    public required string Name { get; init; }
    public string? Version { get; init; }
}

public sealed class WorkspaceFolder
{
    public required string Uri { get; init; }
    public required string Name { get; init; }
}

/// <summary>
/// Opções específicas do roslyn-language-server. <c>autoLoadProjects = 0</c> desliga a descoberta
/// automática: a IDE abre a solução explicitamente com <c>solution/open</c>.
/// </summary>
public sealed class InitializationOptions
{
    public int? AutoLoadProjects { get; init; }
}

public sealed class InitializeResult
{
    public JsonElement? Capabilities { get; init; }
    public ServerInfo? ServerInfo { get; init; }
}

public sealed class ServerInfo
{
    public string Name { get; init; } = string.Empty;
    public string? Version { get; init; }
}

public sealed class EmptyParams
{
    public static readonly EmptyParams Instance = new();
}

public sealed class ClientCapabilities
{
    public WorkspaceClientCapabilities? Workspace { get; init; }
    public TextDocumentClientCapabilities? TextDocument { get; init; }
    public WindowClientCapabilities? Window { get; init; }
    public GeneralClientCapabilities? General { get; init; }
}

public sealed class WorkspaceClientCapabilities
{
    public bool? ApplyEdit { get; init; }
    public WorkspaceEditCapabilities? WorkspaceEdit { get; init; }
    public bool? Configuration { get; init; }
    public bool? WorkspaceFolders { get; init; }
    public DidChangeConfigurationCapabilities? DidChangeConfiguration { get; init; }
    public DidChangeWatchedFilesCapabilities? DidChangeWatchedFiles { get; init; }
    public RefreshCapabilities? Diagnostics { get; init; }
    public WorkspaceSymbolCapabilities? Symbol { get; init; }
}

public sealed class WorkspaceSymbolCapabilities
{
    public bool? DynamicRegistration { get; init; }
}

public sealed class DidChangeWatchedFilesCapabilities
{
    public bool? DynamicRegistration { get; init; }
    public bool? RelativePatternSupport { get; init; }
}

public sealed class DidChangeConfigurationCapabilities
{
    public bool? DynamicRegistration { get; init; }
}

public sealed class RefreshCapabilities
{
    public bool? RefreshSupport { get; init; }
}

public sealed class TextDocumentClientCapabilities
{
    public SynchronizationCapabilities? Synchronization { get; init; }
    public CompletionCapabilities? Completion { get; init; }
    public HoverCapabilities? Hover { get; init; }
    public DefinitionCapabilities? Definition { get; init; }
    public DefinitionCapabilities? Implementation { get; init; }
    public ReferencesCapabilities? References { get; init; }
    public FormattingCapabilities? Formatting { get; init; }
    public CodeActionCapabilities? CodeAction { get; init; }
    public RenameCapabilities? Rename { get; init; }
    public FormattingCapabilities? RangeFormatting { get; init; }
    public PublishDiagnosticsCapabilities? PublishDiagnostics { get; init; }
    public DiagnosticCapabilities? Diagnostic { get; init; }
}

public sealed class SynchronizationCapabilities
{
    public bool? DynamicRegistration { get; init; }
    public bool? WillSave { get; init; }
    public bool? WillSaveWaitUntil { get; init; }
    public bool? DidSave { get; init; }
}

public sealed class CompletionCapabilities
{
    public bool? DynamicRegistration { get; init; }
    public CompletionItemCapabilities? CompletionItem { get; init; }
    public CompletionItemKindCapabilities? CompletionItemKind { get; init; }
    public bool? ContextSupport { get; init; }
    public CompletionListCapabilities? CompletionList { get; init; }
}

public sealed class CompletionItemCapabilities
{
    public bool? SnippetSupport { get; init; }
    public bool? CommitCharactersSupport { get; init; }
    public IReadOnlyList<string>? DocumentationFormat { get; init; }
    public bool? DeprecatedSupport { get; init; }
    public bool? InsertReplaceSupport { get; init; }
    public ResolveSupportCapabilities? ResolveSupport { get; init; }
    public bool? LabelDetailsSupport { get; init; }
}

public sealed class CompletionItemKindCapabilities
{
    public IReadOnlyList<int> ValueSet { get; init; } = [];
}

public sealed class CompletionListCapabilities
{
    public IReadOnlyList<string>? ItemDefaults { get; init; }
}

public sealed class ResolveSupportCapabilities
{
    public IReadOnlyList<string> Properties { get; init; } = [];
}

public sealed class HoverCapabilities
{
    public bool? DynamicRegistration { get; init; }
    public IReadOnlyList<string>? ContentFormat { get; init; }
}

public sealed class DefinitionCapabilities
{
    public bool? DynamicRegistration { get; init; }
    public bool? LinkSupport { get; init; }
}

public sealed class ReferencesCapabilities
{
    public bool? DynamicRegistration { get; init; }
}

public sealed class PublishDiagnosticsCapabilities
{
    public bool? RelatedInformation { get; init; }
    public bool? VersionSupport { get; init; }
}

public sealed class DiagnosticCapabilities
{
    public bool? DynamicRegistration { get; init; }
    public bool? RelatedDocumentSupport { get; init; }
}

public sealed class WindowClientCapabilities
{
    public bool? WorkDoneProgress { get; init; }
}

public sealed class GeneralClientCapabilities
{
    public IReadOnlyList<string>? PositionEncodings { get; init; }
}