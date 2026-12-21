namespace Csharp.Editor.IntegrationTests.Fixtures;

internal static class RepositoryPaths
{
    public static string Root { get; } = FindRoot();

    public static string Samples => Path.Combine(Root, "samples");

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Csharp.Editor.slnx")))
                return directory.FullName;
        }

        throw new InvalidOperationException("Raiz do repositório (Csharp.Editor.slnx) não encontrada.");
    }
}