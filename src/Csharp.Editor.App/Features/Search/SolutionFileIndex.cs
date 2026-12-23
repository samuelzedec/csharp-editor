using Csharp.Editor.App.Features.Explorer;
using Csharp.Editor.Protocol.Roslyn;

namespace Csharp.Editor.App.Features.Search;

/// <summary>
/// Arquivos da solução aberta para o Search Everywhere: a mesma pasta raiz que o explorer mostra,
/// mais as pastas de projeto fora dela, sem as pastas que o explorer ignora (bin, obj, .git…).
/// </summary>
internal static class SolutionFileIndex
{
    public const int MaxFiles = 50_000;

    public static IReadOnlyList<string> Build(SolutionTarget target, CancellationToken cancellationToken)
    {
        var roots = new List<string> { Path.GetFullPath(target.RootDirectory) };
        foreach (var project in target.ProjectPaths)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(project))!;
            if (!roots.Any(root => IsUnder(directory, root)))
                roots.Add(directory);
        }

        var files = new List<string>();
        var pending = new Stack<string>(roots);
        while (pending.Count > 0 && files.Count < MaxFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = pending.Pop();
            try
            {
                files.AddRange(Directory.EnumerateFiles(directory).Take(MaxFiles - files.Count));
                foreach (var child in Directory.EnumerateDirectories(directory))
                {
                    if (!FileTreeLoader.IsIgnored(Path.GetFileName(child)))
                        pending.Push(child);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        return files;
    }

    private static bool IsUnder(string path, string root) =>
        path.StartsWith(root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
        || string.Equals(path, root, StringComparison.OrdinalIgnoreCase);
}