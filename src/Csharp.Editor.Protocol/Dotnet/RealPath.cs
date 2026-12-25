namespace Csharp.Editor.Protocol.Dotnet;

/// <summary>
/// Caminho absoluto com os links simbólicos de cada pasta resolvidos. O MSBuild mistura o caminho
/// recebido com o diretório atual real (no macOS, <c>/var</c> é <c>/private/var</c>): com caminhos
/// diferentes para o mesmo projeto, ele compila duas vezes e tira a referência de projeto do
/// <c>deps.json</c>, e o teste não acha a DLL.
/// </summary>
public static class RealPath
{
    private const int MaxDepth = 16;

    public static string Of(string path) => Resolve(path, MaxDepth);

    private static string Resolve(string path, int depth)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? string.Empty;
        var current = root;
        foreach (var segment in full[root.Length..].Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            if (segment.Length == 0)
                continue;

            current = Path.Combine(current, segment);
            try
            {
                FileSystemInfo entry = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
                // O alvo do link vem como foi gravado e pode passar por outro link (ex.: /var).
                if (entry.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                    current = depth > 0 ? Resolve(target.FullName, depth - 1) : target.FullName;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        return current;
    }
}