namespace Csharp.Editor.Protocol.Lsp.Messages;

public sealed class TextDocumentPositionParams
{
    public required TextDocumentIdentifier TextDocument { get; init; }
    public required LspPosition Position { get; init; }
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