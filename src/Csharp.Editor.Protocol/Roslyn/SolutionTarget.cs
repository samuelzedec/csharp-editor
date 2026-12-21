using Csharp.Editor.Core.Common;

namespace Csharp.Editor.Protocol.Roslyn;

/// <summary>
/// O que abrir no servidor: um arquivo de solução (<c>solution/open</c>) ou, para uma pasta sem
/// solução única, os projetos encontrados nela (<c>project/open</c>).
/// </summary>
public sealed record SolutionTarget(string RootDirectory, string? SolutionPath, IReadOnlyList<string> ProjectPaths)
{
    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", ".git", ".vs", ".idea", "node_modules" };

    public string DisplayName => SolutionPath is not null ? Path.GetFileNameWithoutExtension(SolutionPath) : Path.GetFileName(RootDirectory);

    public static Result<SolutionTarget> Resolve(string path)
    {
        if (File.Exists(path))
        {
            var fullPath = Path.GetFullPath(path);
            return Path.GetExtension(fullPath).ToLowerInvariant() is ".sln" or ".slnx"
                ? new SolutionTarget(Path.GetDirectoryName(fullPath)!, fullPath, [])
                : Error.Validation($"'{path}' não é uma solução (.sln ou .slnx).", RoslynCodes.SolutionNotFound);
        }

        if (!Directory.Exists(path))
            return Error.NotFound($"Nenhuma solução ou pasta encontrada em '{path}'.", RoslynCodes.SolutionNotFound);

        var directory = Path.GetFullPath(path);
        var solutions = Directory.EnumerateFiles(directory)
            .Where(file => Path.GetExtension(file).ToLowerInvariant() is ".sln" or ".slnx")
            .ToList();

        if (solutions.Count == 1)
            return new SolutionTarget(directory, solutions[0], []);

        var projects = FindProjects(directory);
        return projects.Count > 0
            ? new SolutionTarget(directory, null, projects)
            : Error.NotFound($"A pasta '{path}' não tem solução nem projetos C#.", RoslynCodes.SolutionNotFound);
    }

    private static List<string> FindProjects(string root)
    {
        var projects = new List<string>();
        var pending = new Stack<string>([root]);
        while (pending.TryPop(out var directory))
        {
            projects.AddRange(Directory.EnumerateFiles(directory, "*.csproj"));
            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                if (!IgnoredDirectories.Contains(Path.GetFileName(child)))
                    pending.Push(child);
            }
        }

        projects.Sort(StringComparer.Ordinal);
        return projects;
    }
}