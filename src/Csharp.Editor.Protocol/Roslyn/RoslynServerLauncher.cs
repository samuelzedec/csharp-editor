using System.Diagnostics;

using Csharp.Editor.Core.Common;

namespace Csharp.Editor.Protocol.Roslyn;

/// <summary>
/// Monta o comando que inicia o roslyn-language-server: executável indicado em
/// <see cref="RoslynServerOptions.ExecutableEnvironmentVariable"/> ou a ferramenta local
/// (<c>dotnet tool run roslyn-language-server</c>) do manifesto <c>dotnet-tools.json</c> mais próximo.
/// </summary>
public static class RoslynServerLauncher
{
    private static readonly string[] ManifestRelativePaths = ["dotnet-tools.json", Path.Combine(".config", "dotnet-tools.json")];

    public static Result<ProcessStartInfo> CreateStartInfo(RoslynServerOptions options)
    {
        var serverLogs = Path.Combine(options.LogsDirectory, "roslyn");
        string[] serverArguments = ["--stdio", "--logLevel", options.LogLevel, "--extensionLogDirectory", serverLogs, "--telemetryLevel", "off"];

        if (Environment.GetEnvironmentVariable(RoslynServerOptions.ExecutableEnvironmentVariable) is { Length: > 0 } executable)
        {
            if (!File.Exists(executable))
                return Error.NotFound($"O executável do servidor definido em {RoslynServerOptions.ExecutableEnvironmentVariable} não existe: '{executable}'.", RoslynCodes.ServerNotFound);

            return Create(executable, Path.GetDirectoryName(executable)!, serverArguments);
        }

        if (FindToolManifestDirectory(options.ToolManifestSearchRoots) is not { } manifestDirectory)
            return Error.NotFound(
                $"Manifesto de ferramentas com '{RoslynServerOptions.ToolName}' não encontrado. Rode 'dotnet tool restore' na raiz do repositório.",
                RoslynCodes.ServerNotFound);

        return Create("dotnet", manifestDirectory, ["tool", "run", RoslynServerOptions.ToolName, "--", .. serverArguments]);
    }

    public static string? FindToolManifestDirectory(IEnumerable<string> roots)
    {
        foreach (var root in roots)
        {
            for (var directory = new DirectoryInfo(root); directory is not null; directory = directory.Parent)
            {
                foreach (var relative in ManifestRelativePaths)
                {
                    var manifest = Path.Combine(directory.FullName, relative);
                    if (File.Exists(manifest) && File.ReadAllText(manifest).Contains($"\"{RoslynServerOptions.ToolName}\"", StringComparison.Ordinal))
                        return directory.FullName;
                }
            }
        }

        return null;
    }

    private static ProcessStartInfo Create(string fileName, string workingDirectory, IEnumerable<string> arguments)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        startInfo.Environment["DOTNET_NOLOGO"] = "1";
        return startInfo;
    }
}

public static class RoslynCodes
{
    public const string ServerNotFound = "roslyn_server_not_found";
    public const string StartFailed = "roslyn_start_failed";
    public const string InitializeFailed = "roslyn_initialize_failed";
    public const string SolutionNotFound = "solution_not_found";
    public const string NotRunning = "roslyn_not_running";
}