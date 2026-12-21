using System.Collections.Concurrent;

namespace Csharp.Editor.App.Features.Terminal;

/// <summary>
/// Caminho de um link da saída → arquivo que existe. Relativo vale a partir da pasta da solução.
/// A checagem de disco roda fora da UI thread; só os achados ficam em cache (um arquivo que
/// ainda não existe pode aparecer depois do próximo build).
/// </summary>
internal sealed class TerminalLinkResolver
{
    private readonly ConcurrentDictionary<string, bool> _found = new(StringComparer.Ordinal);

    public async Task<string?> ResolveAsync(string target, string? baseDirectory)
    {
        if (FullPath(target, baseDirectory) is not { } path)
            return null;

        if (_found.ContainsKey(path))
            return path;

        if (!await Task.Run(() => File.Exists(path)))
            return null;

        _found[path] = true;
        return path;
    }

    private static string? FullPath(string target, string? baseDirectory)
    {
        try
        {
            if (Path.IsPathFullyQualified(target))
                return Path.GetFullPath(target);

            return baseDirectory is null ? null : Path.GetFullPath(target, baseDirectory);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}