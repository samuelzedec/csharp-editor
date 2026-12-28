using System.Text.RegularExpressions;

using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.Protocol.Dotnet;

/// <summary>
/// Lê os erros e avisos que o MSBuild escreve na saída do console, no formato canônico
/// <c>arquivo(linha,coluna): error CS0103: mensagem [projeto]</c>. Vale para compilador, MSBuild e
/// NuGet (<c>NU1903</c> sai no <c>.csproj</c>, sem posição).
/// </summary>
public static partial class MsBuildDiagnostics
{
    /// <summary>Origem dos diagnostics do build no painel Problemas, separada da do servidor de linguagem.</summary>
    public const string Source = "Build";

    /// <summary>
    /// Diagnostic da linha, ou <c>null</c> quando ela não é um erro ou aviso. Caminho relativo vale a
    /// partir de <paramref name="baseDirectory"/>; sem arquivo (ex.: <c>MSBUILD : error</c>), cai no
    /// projeto entre colchetes.
    /// </summary>
    public static EditorDiagnostic? Parse(string line, string baseDirectory)
    {
        if (Canonical().Match(line) is not { Success: true } match)
            return null;

        var origin = match.Groups["origin"].Value.Trim();
        var project = match.Groups["project"].Success ? match.Groups["project"].Value.Trim() : null;
        var file = IsPath(origin) ? origin : project;
        if (file is null || FullPath(file, baseDirectory) is not { } path)
            return null;

        var lineNumber = Number(match.Groups["line"]);
        var column = Number(match.Groups["column"]);
        var start = new TextPosition(Math.Max(0, lineNumber - 1), Math.Max(0, column - 1));
        var severity = match.Groups["severity"].Value == "error" ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning;
        return new EditorDiagnostic(
            DocumentUri.FromFilePath(path),
            new TextRange(start, start),
            severity,
            match.Groups["message"].Value.Trim(),
            match.Groups["code"].Value,
            Source);
    }

    /// <summary>
    /// Diagnostics de toda a saída, sem repetidos: o <c>-v:minimal</c> repete cada um no resumo do fim e
    /// o mesmo arquivo sai uma vez por target framework.
    /// </summary>
    public static IReadOnlyList<EditorDiagnostic> ParseAll(IEnumerable<string> lines, string baseDirectory)
    {
        HashSet<(DocumentUri, TextPosition, string?, string)> seen = [];
        List<EditorDiagnostic> diagnostics = [];
        foreach (var line in lines)
        {
            if (Parse(line, baseDirectory) is { } diagnostic && seen.Add((diagnostic.Uri, diagnostic.Range.Start, diagnostic.Code, diagnostic.Message)))
                diagnostics.Add(diagnostic);
        }

        return diagnostics;
    }

    private static bool IsPath(string origin) =>
        origin.Contains(Path.DirectorySeparatorChar, StringComparison.Ordinal)
        || origin.Contains(Path.AltDirectorySeparatorChar, StringComparison.Ordinal)
        || Path.HasExtension(origin);

    private static string? FullPath(string file, string baseDirectory)
    {
        try
        {
            return Path.GetFullPath(file, baseDirectory);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static int Number(Group group) => group.Success && int.TryParse(group.ValueSpan, out var value) ? value : 0;

    [GeneratedRegex(@"^\s*(?<origin>.+?)(?:\((?<line>\d+)(?:,(?<column>\d+))?(?:,\d+,\d+)?\))?\s*:\s*(?<severity>error|warning)\s+(?<code>[A-Za-z]+\d+)\s*:\s*(?<message>.*?)(?:\s+\[(?<project>[^\]]+)\])?\s*$")]
    private static partial Regex Canonical();
}