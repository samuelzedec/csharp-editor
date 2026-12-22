namespace Csharp.Editor.Protocol.Lsp.Messages;

public sealed class TextDocumentPositionParams
{
    public required TextDocumentIdentifier TextDocument { get; init; }
    public required LspPosition Position { get; init; }
}

public sealed class CodeLensParams
{
    public required TextDocumentIdentifier TextDocument { get; init; }
}

public sealed class ReferenceContext
{
    public bool IncludeDeclaration { get; init; }
}

public sealed class ReferenceParams
{
    public required TextDocumentIdentifier TextDocument { get; init; }
    public required LspPosition Position { get; init; }
    public required ReferenceContext Context { get; init; }
}

public sealed class WorkspaceSymbolParams
{
    public required string Query { get; init; }
}

public sealed class CompletionContext
{
    /// <summary>1 = invocado (Ctrl+Space ou digitação), 2 = caractere de gatilho.</summary>
    public int TriggerKind { get; init; } = 1;
    public string? TriggerCharacter { get; init; }
}

public sealed class CompletionParams
{
    public required TextDocumentIdentifier TextDocument { get; init; }
    public required LspPosition Position { get; init; }
    public CompletionContext? Context { get; init; }
}
public sealed class FormattingOptions
{
    public int TabSize { get; init; }
    public bool InsertSpaces { get; init; }
}

public sealed class DocumentFormattingParams
{
    public required TextDocumentIdentifier TextDocument { get; init; }
    public required FormattingOptions Options { get; init; }
}

public sealed class DocumentRangeFormattingParams
{
    public required TextDocumentIdentifier TextDocument { get; init; }
    public required LspRange Range { get; init; }
    public required FormattingOptions Options { get; init; }
}

public sealed class FormattingCapabilities
{
    public bool? DynamicRegistration { get; init; }
}
public sealed class CodeActionParams
{
    public required TextDocumentIdentifier TextDocument { get; init; }
    public required LspRange Range { get; init; }
    public required CodeActionContext Context { get; init; }
}

public sealed class CodeActionContext
{
    public IReadOnlyList<System.Text.Json.JsonElement> Diagnostics { get; init; } = [];
    public int? TriggerKind { get; init; }
}

public sealed class CodeActionCapabilities
{
    public bool? DynamicRegistration { get; init; }
    public CodeActionLiteralSupport? CodeActionLiteralSupport { get; init; }
    public bool? IsPreferredSupport { get; init; }
    public bool? DisabledSupport { get; init; }
    public bool? DataSupport { get; init; }
    public ResolveSupportCapabilities? ResolveSupport { get; init; }
}

public sealed class CodeActionLiteralSupport
{
    public required CodeActionKindValueSet CodeActionKind { get; init; }
}

public sealed class CodeActionKindValueSet
{
    public required IReadOnlyList<string> ValueSet { get; init; }
}

/// <summary>Diagnostic enviado ao servidor no contexto de <c>textDocument/codeAction</c>.</summary>
public sealed class LspDiagnosticOut
{
    public required LspRange Range { get; init; }
    public int Severity { get; init; }
    public string? Code { get; init; }
    public string? Source { get; init; }
    public string Message { get; init; } = string.Empty;
}
public sealed class RenameParams
{
    public required TextDocumentIdentifier TextDocument { get; init; }
    public required LspPosition Position { get; init; }
    public required string NewName { get; init; }
}

public sealed class RenameCapabilities
{
    public bool? DynamicRegistration { get; init; }
    public bool? PrepareSupport { get; init; }
}