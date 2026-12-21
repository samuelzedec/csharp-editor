namespace Csharp.Editor.Core.Diagnostics;

public readonly record struct DiagnosticSummary(int Errors, int Warnings)
{
    public static DiagnosticSummary From(IEnumerable<EditorDiagnostic> diagnostics)
    {
        var (errors, warnings) = (0, 0);
        foreach (var diagnostic in diagnostics)
        {
            switch (diagnostic.Severity)
            {
                case DiagnosticSeverity.Error: errors++; break;
                case DiagnosticSeverity.Warning: warnings++; break;
            }
        }

        return new DiagnosticSummary(errors, warnings);
    }
}
