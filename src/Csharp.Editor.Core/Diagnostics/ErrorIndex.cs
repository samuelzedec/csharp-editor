namespace Csharp.Editor.Core.Diagnostics;

/// <summary>
/// Arquivos com erro e todas as pastas que os contêm, para sublinhar a árvore até a raiz (estilo Rider).
/// Consultas em O(1); caminhos comparados sem diferenciar maiúsculas, como o explorer.
/// </summary>
public sealed class ErrorIndex
{
    public static readonly ErrorIndex Empty = new([]);

    private readonly HashSet<string> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _directories = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="filesWithErrors">Caminhos absolutos dos arquivos com ao menos um erro.</param>
    public ErrorIndex(IEnumerable<string> filesWithErrors)
    {
        foreach (var file in filesWithErrors)
        {
            var normalized = Normalize(file);
            if (!_files.Add(normalized))
                continue;

            for (var directory = Path.GetDirectoryName(normalized); !string.IsNullOrEmpty(directory) && _directories.Add(directory); directory = Path.GetDirectoryName(directory))
            {
            }
        }
    }

    /// <summary>Monta o índice só com diagnostics de severidade erro (avisos não sublinham).</summary>
    public static ErrorIndex From(IEnumerable<EditorDiagnostic> diagnostics) =>
        new(diagnostics
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic => diagnostic.Uri.ToFilePath())
            .Where(path => path.IsSuccess)
            .Select(path => path.Value!));

    public bool IsEmpty => _files.Count == 0;

    public int FileCount => _files.Count;

    public bool FileHasError(string path) => _files.Contains(Normalize(path));

    public bool DirectoryHasError(string directory) => _directories.Contains(Normalize(directory));

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}