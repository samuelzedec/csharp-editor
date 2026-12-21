namespace Csharp.Editor.Protocol.Lsp.Messages;

public sealed class DidChangeWatchedFilesParams
{
    public required IReadOnlyList<FileEvent> Changes { get; init; }
}

public sealed class FileEvent
{
    public required string Uri { get; init; }

    /// <summary>1 = criado, 2 = alterado, 3 = apagado.</summary>
    public int Type { get; init; }
}