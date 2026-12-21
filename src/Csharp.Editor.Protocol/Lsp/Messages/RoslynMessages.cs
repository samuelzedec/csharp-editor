using System.Text.Json;

namespace Csharp.Editor.Protocol.Lsp.Messages;

/// <summary>Parâmetros de <c>solution/open</c> (cliente → servidor, notificação).</summary>
public sealed class OpenSolutionParams
{
    public required string Solution { get; init; }
}

/// <summary>Parâmetros de <c>project/open</c> (cliente → servidor, notificação).</summary>
public sealed class OpenProjectParams
{
    public required IReadOnlyList<string> Projects { get; init; }
}

/// <summary>Parâmetros de <c>workspace/_roslyn_restore</c> (cliente → servidor, request). Lista vazia restaura tudo.</summary>
public sealed class RestoreParams
{
    public IReadOnlyList<string> ProjectFilePaths { get; init; } = [];
}

public sealed class RestoreResult
{
    public bool Success { get; init; }
}

/// <summary>Parâmetros de <c>window/_roslyn_showToast</c> (servidor → cliente, notificação).</summary>
public sealed class ShowToastParams
{
    public int MessageType { get; init; }
    public string Message { get; init; } = string.Empty;
}

public sealed class ProgressParams
{
    public JsonElement Token { get; init; }
    public JsonElement Value { get; init; }
}

public sealed class WorkDoneProgressValue
{
    public string Kind { get; init; } = string.Empty;
    public string? Title { get; init; }
    public string? Message { get; init; }
    public int? Percentage { get; init; }
}