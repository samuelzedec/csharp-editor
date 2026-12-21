namespace Csharp.Editor.App.Features.Explorer;

/// <summary>
/// Lê o conteúdo de uma pasta para o explorer: pastas primeiro, depois arquivos, em ordem alfabética,
/// ignorando pastas de build e de ferramentas. Roda fora da UI thread.
/// </summary>
internal static class FileTreeLoader
{
    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", ".git", ".vs", ".idea" };

    public static bool IsIgnored(string directoryName) => IgnoredDirectories.Contains(directoryName);

    public static Task<IReadOnlyList<FileTreeNode>> LoadChildrenAsync(string directory, int depth, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<FileTreeNode>>(() => LoadChildren(directory, depth, cancellationToken), cancellationToken);

    private static List<FileTreeNode> LoadChildren(string directory, int depth, CancellationToken cancellationToken)
    {
        var info = new DirectoryInfo(directory);
        if (!info.Exists)
            return [];

        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false, AttributesToSkip = FileAttributes.System };
        var directories = new List<FileTreeNode>();
        var files = new List<FileTreeNode>();
        foreach (var entry in info.EnumerateFileSystemInfos("*", options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry is DirectoryInfo)
            {
                if (!IsIgnored(entry.Name))
                    directories.Add(new FileTreeNode(entry.FullName, isDirectory: true, depth));
            }
            else if (entry.Name != ".DS_Store")
            {
                files.Add(new FileTreeNode(entry.FullName, isDirectory: false, depth));
            }
        }

        directories.Sort(static (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        files.Sort(static (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        return [.. directories, .. files];
    }
}
