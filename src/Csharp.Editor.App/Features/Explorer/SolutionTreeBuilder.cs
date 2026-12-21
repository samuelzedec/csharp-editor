using System.Xml;

using Csharp.Editor.Protocol.Roslyn;

using Microsoft.VisualStudio.SolutionPersistence;
using Microsoft.VisualStudio.SolutionPersistence.Model;
using Microsoft.VisualStudio.SolutionPersistence.Serializer;

namespace Csharp.Editor.App.Features.Explorer;

/// <summary>
/// Monta o modo Solução: solução → pastas de solução e projetos (na ordem em que a biblioteca devolve, lido com a
/// biblioteca oficial <c>Microsoft.VisualStudio.SolutionPersistence</c>) → conteúdo da pasta de cada projeto.
/// Sem arquivo de solução (pasta com projetos), lista os projetos encontrados.
/// </summary>
internal static class SolutionTreeBuilder
{
    public static Task<SolutionTree> BuildAsync(SolutionTarget target, CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            if (target.SolutionPath is { } solutionPath && SolutionSerializers.GetSerializerByMoniker(solutionPath) is { } serializer)
            {
                try
                {
                    var model = await serializer.OpenAsync(solutionPath, cancellationToken);
                    return new SolutionTree(FromModel(solutionPath, model), Error: null);
                }
                catch (Exception exception) when (exception is SolutionException or XmlException or IOException or InvalidDataException or FormatException)
                {
                    return new SolutionTree(FromProjects(target), exception.Message);
                }
            }

            return new SolutionTree(FromProjects(target), Error: null);
        }, cancellationToken);

    private static FileTreeNode FromModel(string solutionPath, SolutionModel model)
    {
        var solutionDirectory = Path.GetDirectoryName(solutionPath)!;

        List<FileTreeNode> ChildrenOf(SolutionFolderModel? parent, int depth)
        {
            var children = new List<FileTreeNode>();
            foreach (var folder in model.SolutionFolders.Where(folder => folder.Parent == parent))
            {
                children.Add(new FileTreeNode(
                    $"{solutionPath}#{folder.Path}",
                    FileTreeNodeKind.SolutionFolder,
                    depth,
                    folder.ActualDisplayName,
                    ChildrenOf(folder, depth + 1)));
            }

            foreach (var project in model.SolutionProjects.Where(project => project.Parent == parent))
                children.Add(new FileTreeNode(Resolve(solutionDirectory, project.FilePath), FileTreeNodeKind.Project, depth, project.ActualDisplayName));

            if (parent?.Files is { } files)
            {
                foreach (var file in files)
                    children.Add(new FileTreeNode(Resolve(solutionDirectory, file), FileTreeNodeKind.File, depth));
            }

            return children;
        }

        return new FileTreeNode(solutionPath, FileTreeNodeKind.Solution, depth: 0, Path.GetFileNameWithoutExtension(solutionPath), ChildrenOf(null, depth: 1));
    }

    private static FileTreeNode FromProjects(SolutionTarget target)
    {
        var projects = target.ProjectPaths
            .Select(path => new FileTreeNode(path, FileTreeNodeKind.Project, depth: 1, Path.GetFileNameWithoutExtension(path)))
            .ToList();
        return new FileTreeNode(target.SolutionPath ?? target.RootDirectory, FileTreeNodeKind.Solution, depth: 0, target.DisplayName, projects);
    }

    private static string Resolve(string baseDirectory, string relativePath) =>
        Path.GetFullPath(Path.Combine(baseDirectory, relativePath.Replace('\\', Path.DirectorySeparatorChar)));
}

/// <summary>Raiz do modo Solução; <see cref="Error"/> preenchido quando o arquivo de solução não pôde ser lido.</summary>
internal sealed record SolutionTree(FileTreeNode Root, string? Error);