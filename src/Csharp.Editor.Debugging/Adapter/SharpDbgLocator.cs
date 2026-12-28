using System.Reflection;

namespace Csharp.Editor.Debugging.Adapter;

/// <summary>
/// Onde está o <c>SharpDbg.Cli.dll</c> (ADR-0025): variável <c>CSHARP_EDITOR_SHARPDBG</c>, a pasta
/// <c>sharpdbg</c> ao lado da IDE, <c>Contents/Resources/sharpdbg</c> no pacote <c>.app</c> e, em
/// desenvolvimento e nos testes, o pacote no cache do NuGet, na versão fixada no build.
/// </summary>
public static class SharpDbgLocator
{
    public const string FileName = "SharpDbg.Cli.dll";
    public const string OverrideVariable = "CSHARP_EDITOR_SHARPDBG";

    public static string? Find() => Find(AppContext.BaseDirectory, Environment.GetEnvironmentVariable, File.Exists);

    internal static string? Find(string baseDirectory, Func<string, string?> variable, Func<string, bool> exists) =>
        Candidates(baseDirectory, variable).FirstOrDefault(exists);

    internal static IEnumerable<string> Candidates(string baseDirectory, Func<string, string?> variable)
    {
        if (variable(OverrideVariable) is { Length: > 0 } overridden)
            yield return overridden;

        yield return Path.Combine(baseDirectory, "sharpdbg", FileName);
        yield return Path.GetFullPath(Path.Combine(baseDirectory, "..", "Resources", "sharpdbg", FileName));
        if (Version is { } version && PackagesRoot(variable) is { } packages)
            yield return Path.Combine(packages, "sharpdbg.cli", version, "tools", "net11.0", "any", FileName);
    }

    /// <summary>Versão do <c>SharpDbg.Cli</c> com que a IDE foi compilada.</summary>
    public static string? Version { get; } = typeof(SharpDbgLocator).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(attribute => attribute.Key == "SharpDbgVersion")?.Value;

    private static string? PackagesRoot(Func<string, string?> variable)
    {
        if (variable("NUGET_PACKAGES") is { Length: > 0 } custom)
            return custom;

        var home = variable("HOME") is { Length: > 0 } unix ? unix : variable("USERPROFILE");
        return string.IsNullOrEmpty(home) ? null : Path.Combine(home, ".nuget", "packages");
    }
}