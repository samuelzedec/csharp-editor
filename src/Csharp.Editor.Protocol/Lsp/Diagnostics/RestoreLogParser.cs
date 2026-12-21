using System.Text.RegularExpressions;

using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.Protocol.Lsp.Diagnostics;

/// <summary>Resultado de uma linha do log do restore: erro/aviso NuGet de um projeto, ou projeto restaurado.</summary>
public abstract record RestoreLogEntry(DocumentUri Project)
{
    public sealed record Problem(DocumentUri Project, EditorDiagnostic Diagnostic) : RestoreLogEntry(Project);

    public sealed record Restored(DocumentUri Project) : RestoreLogEntry(Project);
}

/// <summary>
/// O roslyn-language-server roda o restore e só repassa a saída como <c>window/logMessage</c>; erros de
/// restore (<c>NU*</c>) não viram diagnostics. Aqui se lê o formato canônico do MSBuild
/// (<c>caminho : error NU1010: mensagem</c>), que não depende do idioma do log (ADR-0012).
/// </summary>
public static partial class RestoreLogParser
{
    public const string Source = "NuGet";

    public static RestoreLogEntry? Parse(string message)
    {
        if (ProblemLine().Match(message) is { Success: true } problem && ProjectUri(problem.Groups["file"].Value) is { } project)
        {
            var severity = problem.Groups["severity"].Value == "error" ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning;
            var diagnostic = new EditorDiagnostic(
                project,
                new TextRange(new TextPosition(0, 0), new TextPosition(0, 0)),
                severity,
                problem.Groups["message"].Value.Trim(),
                problem.Groups["code"].Value,
                Source);
            return new RestoreLogEntry.Problem(project, diagnostic);
        }

        if (RestoredLine().Match(message) is { Success: true } restored && ProjectUri(restored.Groups["file"].Value) is { } restoredProject)
            return new RestoreLogEntry.Restored(restoredProject);

        return null;
    }

    private static DocumentUri? ProjectUri(string path)
    {
        try
        {
            return DocumentUri.FromFilePath(path.Trim());
        }
        catch (Exception exception) when (exception is ArgumentException or UriFormatException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"(?<file>(?:[A-Za-z]:)?[\\/][^:]*?\.\w*proj)\s*:\s*(?<severity>error|warning)\s+(?<code>NU\d+)\s*:\s*(?<message>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex ProblemLine();

    [GeneratedRegex(@"\bRestored\s+(?<file>(?:[A-Za-z]:)?[\\/]\S*?\.\w*proj)\b", RegexOptions.CultureInvariant)]
    private static partial Regex RestoredLine();
}