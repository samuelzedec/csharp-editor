namespace Csharp.Editor.App.Features.Explorer;

/// <summary>
/// Lê o conteúdo de uma pasta para o explorer: pastas primeiro, depois arquivos, em ordem alfabética,
/// ignorando pastas de build e de ferramentas. Com <c>nest</c>, aninha arquivos dependentes pelo nome
/// (<c>X.axaml.cs</c> sob <c>X.axaml</c>, <c>appsettings.Development.json</c> sob <c>appsettings.json</c>).
/// Roda fora da UI thread.
/// </summary>
internal static class FileTreeLoader
{
    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", ".git", ".vs", ".idea" };
    private static readonly HashSet<string> IgnoredFiles = new(StringComparer.Ordinal) { ".DS_Store" };

    public static bool IsIgnored(string directoryName) => IgnoredDirectories.Contains(directoryName);

    public static Task<IReadOnlyList<FileTreeNode>> LoadChildrenAsync(string directory, int depth, bool nest, CancellationToken cancellationToken) =>
        Task.Run(() => LoadChildren(directory, depth, nest, cancellationToken), cancellationToken);

    public static IReadOnlyList<FileTreeNode> LoadChildren(string directory, int depth, bool nest, CancellationToken cancellationToken)
    {
        var info = new DirectoryInfo(directory);
        if (!info.Exists)
            return [];

        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false, AttributesToSkip = FileAttributes.System };
        var directories = new List<string>();
        var files = new List<string>();
        foreach (var entry in info.EnumerateFileSystemInfos("*", options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry is DirectoryInfo)
            {
                if (!IsIgnored(entry.Name))
                    directories.Add(entry.FullName);
            }
            else if (!IgnoredFiles.Contains(entry.Name))
            {
                files.Add(entry.FullName);
            }
        }

        directories.Sort(CompareByName);
        files.Sort(CompareByName);

        var result = new List<FileTreeNode>(directories.Count + files.Count);
        result.AddRange(directories.Select(path => new FileTreeNode(path, FileTreeNodeKind.Folder, depth)));
        result.AddRange(nest ? NestFiles(files, depth) : files.Select(path => new FileTreeNode(path, FileTreeNodeKind.File, depth)));
        return result;
    }

    /// <summary>Nome do arquivo sob o qual <paramref name="fileName"/> deve aparecer, se existir entre <paramref name="siblings"/>.</summary>
    public static string? FindNestingParent(string fileName, IReadOnlySet<string> siblings)
    {
        var lastDot = fileName.LastIndexOf('.');
        if (lastDot <= 0)
            return null;

        var withoutExtension = fileName[..lastDot];
        if (withoutExtension.Contains('.', StringComparison.Ordinal) && siblings.Contains(withoutExtension))
            return withoutExtension;

        var firstDot = fileName.IndexOf('.', StringComparison.Ordinal);
        if (firstDot > 0 && firstDot < lastDot)
        {
            var candidate = string.Concat(fileName.AsSpan(0, firstDot), fileName.AsSpan(lastDot));
            if (siblings.Contains(candidate))
                return candidate;
        }

        return null;
    }

    private static IEnumerable<FileTreeNode> NestFiles(List<string> files, int depth)
    {
        var names = files.ToDictionary(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);
        var nameSet = names.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var nested = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names.Keys)
        {
            if (FindNestingParent(name, nameSet) is { } parent && FindNestingParent(parent, nameSet) is null)
            {
                if (!nested.TryGetValue(parent, out var list))
                    nested[parent] = list = [];
                list.Add(names[name]);
            }
        }

        var nestedPaths = nested.Values.SelectMany(list => list).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in files)
        {
            if (nestedPaths.Contains(path))
                continue;

            var children = nested.TryGetValue(Path.GetFileName(path), out var list)
                ? list.Order(Comparer<string>.Create(CompareByName)).Select(child => new FileTreeNode(child, FileTreeNodeKind.File, depth + 1)).ToList()
                : null;
            yield return new FileTreeNode(path, FileTreeNodeKind.File, depth, presetChildren: children);
        }
    }

    private static int CompareByName(string a, string b) =>
        StringComparer.OrdinalIgnoreCase.Compare(Path.GetFileName(a), Path.GetFileName(b));
}