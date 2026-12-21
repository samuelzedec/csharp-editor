using Csharp.Editor.Core.Text;

namespace Csharp.Editor.Protocol.Lsp.Messages;

public sealed class LspPosition
{
    public int Line { get; init; }
    public int Character { get; init; }

    public static LspPosition From(TextPosition position) => new() { Line = position.Line, Character = position.Character };

    public TextPosition ToTextPosition() => new(Math.Max(0, Line), Math.Max(0, Character));
}

public sealed class LspRange
{
    public required LspPosition Start { get; init; }
    public required LspPosition End { get; init; }

    public static LspRange From(TextRange range) => new() { Start = LspPosition.From(range.Start), End = LspPosition.From(range.End) };

    public TextRange ToTextRange()
    {
        var start = Start.ToTextPosition();
        var end = End.ToTextPosition();
        return end < start ? new TextRange(start, start) : new TextRange(start, end);
    }
}

public sealed class TextDocumentIdentifier
{
    public required string Uri { get; init; }
}

public sealed class VersionedTextDocumentIdentifier
{
    public required string Uri { get; init; }
    public int Version { get; init; }
}

public sealed class TextDocumentItem
{
    public required string Uri { get; init; }
    public required string LanguageId { get; init; }
    public int Version { get; init; }
    public required string Text { get; init; }
}

public sealed class DidOpenTextDocumentParams
{
    public required TextDocumentItem TextDocument { get; init; }
}

public sealed class TextDocumentContentChangeEvent
{
    public LspRange? Range { get; init; }
    public required string Text { get; init; }
}

public sealed class DidChangeTextDocumentParams
{
    public required VersionedTextDocumentIdentifier TextDocument { get; init; }
    public required IReadOnlyList<TextDocumentContentChangeEvent> ContentChanges { get; init; }
}

public sealed class DidSaveTextDocumentParams
{
    public required TextDocumentIdentifier TextDocument { get; init; }
}

public sealed class DidCloseTextDocumentParams
{
    public required TextDocumentIdentifier TextDocument { get; init; }
}