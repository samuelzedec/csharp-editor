using System.Text.Json;

using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.Protocol.Lsp.Messages;

public sealed class LspDiagnostic
{
    public required LspRange Range { get; init; }
    public int? Severity { get; init; }
    public JsonElement? Code { get; init; }
    public string? Source { get; init; }
    public string Message { get; init; } = string.Empty;

    public EditorDiagnostic ToEditorDiagnostic(DocumentUri uri) => new(
        uri,
        Range.ToTextRange(),
        Severity is >= 1 and <= 4 ? (DiagnosticSeverity)Severity.Value : DiagnosticSeverity.Error,
        Message,
        Code switch
        {
            { ValueKind: JsonValueKind.String } code => code.GetString(),
            { ValueKind: JsonValueKind.Number } code => code.GetRawText(),
            _ => null,
        },
        Source);
}

public sealed class DocumentDiagnosticParams
{
    public required TextDocumentIdentifier TextDocument { get; init; }
    public string? Identifier { get; init; }
    public string? PreviousResultId { get; init; }
}

/// <summary>Resposta de <c>textDocument/diagnostic</c>: <c>kind</c> é <c>full</c> ou <c>unchanged</c>.</summary>
public sealed class DocumentDiagnosticReport
{
    public string Kind { get; init; } = DiagnosticReportKind.Full;
    public string? ResultId { get; init; }
    public IReadOnlyList<LspDiagnostic>? Items { get; init; }
}

public static class DiagnosticReportKind
{
    public const string Full = "full";
    public const string Unchanged = "unchanged";
}

public sealed class PreviousResultId
{
    public required string Uri { get; init; }
    public required string Value { get; init; }
}

public sealed class WorkspaceDiagnosticParams
{
    public string? Identifier { get; init; }
    public IReadOnlyList<PreviousResultId> PreviousResultIds { get; init; } = [];

    /// <summary>Com ele, os resultados chegam por <c>$/progress</c> assim que são calculados.</summary>
    public string? PartialResultToken { get; init; }
}

public sealed class WorkspaceDocumentDiagnosticReport
{
    public required string Uri { get; init; }
    public int? Version { get; init; }
    public string Kind { get; init; } = DiagnosticReportKind.Full;
    public string? ResultId { get; init; }
    public IReadOnlyList<LspDiagnostic>? Items { get; init; }
}

public sealed class WorkspaceDiagnosticReport
{
    public IReadOnlyList<WorkspaceDocumentDiagnosticReport> Items { get; init; } = [];
}

public sealed class PublishDiagnosticsParams
{
    public required string Uri { get; init; }
    public int? Version { get; init; }
    public IReadOnlyList<LspDiagnostic> Diagnostics { get; init; } = [];
}