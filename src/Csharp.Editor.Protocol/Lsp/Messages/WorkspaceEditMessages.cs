using System.Text.Json;

namespace Csharp.Editor.Protocol.Lsp.Messages;

public sealed class LspTextEdit
{
    public required LspRange Range { get; init; }
    public required string NewText { get; init; }
}

/// <summary>Parâmetros de <c>workspace/applyEdit</c>; <see cref="Edit"/> fica bruto e é lido pelo mapeador.</summary>
public sealed class ApplyWorkspaceEditParams
{
    public string? Label { get; init; }
    public JsonElement Edit { get; init; }
}

public sealed class ApplyWorkspaceEditResult
{
    public bool Applied { get; init; }
    public string? FailureReason { get; init; }
}

public sealed class WorkspaceEditCapabilities
{
    public bool? DocumentChanges { get; init; }
    public IReadOnlyList<string>? ResourceOperations { get; init; }
    public string? FailureHandling { get; init; }
}