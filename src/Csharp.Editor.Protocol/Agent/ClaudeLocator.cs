using Csharp.Editor.Core.Common;

namespace Csharp.Editor.Protocol.Agent;

/// <summary>
/// Encontra o Claude Code instalado pelo usuário: caminho configurado, variável de ambiente,
/// <c>PATH</c> e as pastas de instalação conhecidas (um app aberto pelo Finder não herda o
/// <c>PATH</c> do shell).
/// </summary>
public static class ClaudeLocator
{
    public static Result<string> Find(string? configuredPath) =>
        Find(
            configuredPath ?? Environment.GetEnvironmentVariable(ClaudeOptions.ExecutableEnvironmentVariable),
            Environment.GetEnvironmentVariable("PATH"),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            OperatingSystem.IsWindows(),
            File.Exists);

    internal static Result<string> Find(string? configuredPath, string? path, string home, bool isWindows, Func<string, bool> exists)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            return exists(configuredPath)
                ? configuredPath
                : Error.NotFound($"O Claude Code configurado não existe: '{configuredPath}'.", ClaudeCodes.NotFound);
        }

        string[] names = isWindows ? ["claude.exe", "claude.cmd"] : ["claude"];
        var directories = (path ?? string.Empty)
            .Split(isWindows ? ';' : ':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Concat(KnownDirectories(home, isWindows));

        foreach (var directory in directories)
        {
            foreach (var name in names)
            {
                var candidate = Path.Combine(directory, name);
                if (exists(candidate))
                    return candidate;
            }
        }

        return Error.NotFound("O Claude Code não está instalado, ou não foi encontrado. Instale-o ou informe o caminho nas configurações.", ClaudeCodes.NotFound);
    }

    private static string[] KnownDirectories(string home, bool isWindows) => isWindows
        ? [Path.Combine(home, ".local", "bin"), Path.Combine(home, "AppData", "Roaming", "npm")]
        : [Path.Combine(home, ".local", "bin"), "/opt/homebrew/bin", "/usr/local/bin", Path.Combine(home, ".claude", "local")];
}