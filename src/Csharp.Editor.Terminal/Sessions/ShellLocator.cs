namespace Csharp.Editor.Terminal.Sessions;

/// <summary>Shell padrão: <c>$SHELL</c> no macOS e Linux; PowerShell 7, Windows PowerShell ou <c>cmd</c> no Windows.</summary>
public static class ShellLocator
{
    public static (string Shell, IReadOnlyList<string> Arguments) Resolve(
        bool isWindows,
        bool isMacOS,
        Func<string, string?> environment,
        Func<string, bool> exists)
    {
        if (isWindows)
        {
            var paths = (environment("PATH") ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var candidate in new[] { "pwsh.exe", "powershell.exe" })
            {
                if (paths.Select(path => Path.Combine(path, candidate)).FirstOrDefault(exists) is { } found)
                    return (found, ["-NoLogo"]);
            }

            return (environment("COMSPEC") ?? "cmd.exe", []);
        }

        var shell = environment("SHELL") is { Length: > 0 } configured && exists(configured)
            ? configured
            : new[] { "/bin/zsh", "/bin/bash", "/bin/sh" }.FirstOrDefault(exists) ?? "/bin/sh";

        // No macOS os terminais abrem shell de login (carrega o PATH do perfil), como o Terminal.app.
        return (shell, isMacOS ? ["-l"] : []);
    }

    public static (string Shell, IReadOnlyList<string> Arguments) ForCurrentSystem() =>
        Resolve(OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(), Environment.GetEnvironmentVariable, File.Exists);
}