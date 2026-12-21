namespace Csharp.Editor.IntegrationTests.Fixtures;

/// <summary>
/// Cópia temporária de uma solução de <c>samples/</c>, sem <c>bin/</c> e <c>obj/</c>, apagada no fim.
/// </summary>
internal sealed class SampleWorkspace : IDisposable
{
    private static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj" };

    public string Root { get; }

    private SampleWorkspace(string root) => Root = root;

    public static SampleWorkspace Copy(string sampleName)
    {
        var source = Path.Combine(RepositoryPaths.Samples, sampleName);
        var destination = Path.Combine(Path.GetTempPath(), "csharp-editor-tests", $"{sampleName}-{Guid.NewGuid():N}");
        CopyDirectory(source, destination);
        return new SampleWorkspace(destination);
    }

    public string PathOf(params string[] relative) => Path.Combine([Root, .. relative]);

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));

        foreach (var directory in Directory.EnumerateDirectories(source))
        {
            if (!Skipped.Contains(Path.GetFileName(directory)))
                CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}