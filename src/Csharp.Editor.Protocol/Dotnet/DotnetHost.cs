namespace Csharp.Editor.Protocol.Dotnet;

/// <summary>
/// Caminho absoluto do <c>dotnet</c>, para quem o abre sem passar pelo <c>PATH</c> (o PTY do Executar).
/// Vem do <c>DOTNET_HOST_PATH</c> quando o processo roda sob o SDK e, sem ele, da busca no <c>PATH</c>
/// (que a App já trouxe do shell de login, ADR-0020).
/// </summary>
public static class DotnetHost
{
    public static string Find() => Find(Environment.GetEnvironmentVariable, File.Exists);

    internal static string Find(Func<string, string?> variable, Func<string, bool> exists)
    {
        if (variable("DOTNET_HOST_PATH") is { Length: > 0 } host && exists(host))
            return host;

        var name = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        foreach (var directory in (variable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory, name);
            if (exists(candidate))
                return candidate;
        }

        return name;
    }
}