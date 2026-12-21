using Csharp.Editor.Core.Text;

namespace Csharp.Editor.Core.Diagnostics;

public sealed record EditorDiagnostic(
    DocumentUri Uri,
    TextRange Range,
    DiagnosticSeverity Severity,
    string Message,
    string? Code = null,
    string? Source = null);
