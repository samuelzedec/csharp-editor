using System.Diagnostics;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;

namespace Csharp.Editor.Protocol.Data;

/// <summary>Onde está e como iniciar o servidor de dados.</summary>
/// <param name="SearchRoots">Pastas de onde subir procurando o build do servidor, quando a IDE roda do repositório.</param>
public sealed record DataServerOptions(string LogsDirectory, IReadOnlyList<string> SearchRoots)
{
    public const string ExecutableEnvironmentVariable = "CSHARP_EDITOR_DATA_SERVER";
    public const string AssemblyName = "Csharp.Editor.Data.Server";

    /// <summary>Caminho explícito do servidor (<c>.dll</c> ou executável); tem prioridade sobre o resto.</summary>
    public string? ServerPath { get; init; }
}

/// <summary>
/// Encontra o servidor de dados: caminho explícito, variável de ambiente, a pasta <c>data-server</c> da IDE
/// publicada (ao lado do executável ou nos recursos do pacote <c>.app</c>) e, rodando do repositório, o build mais recente do projeto. Uma <c>.dll</c> roda com o <c>dotnet</c>.
/// </summary>
public static class DataServerLauncher
{
    private static readonly string FileName = DataServerOptions.AssemblyName + ".dll";

    public static Result<ProcessStartInfo> CreateStartInfo(DataServerOptions options)
    {
        if (Find(options) is not { } path)
            return Error.NotFound(
                $"Servidor de dados não encontrado. Rode 'dotnet build' na solução ou defina {DataServerOptions.ExecutableEnvironmentVariable} com o caminho de {FileName}.",
                DataCodes.ServerNotFound);

        var startInfo = path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? new ProcessStartInfo("dotnet") { ArgumentList = { path } }
            : new ProcessStartInfo(path);
        startInfo.WorkingDirectory = Path.GetDirectoryName(path)!;
        startInfo.RedirectStandardInput = true;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.UseShellExecute = false;
        startInfo.CreateNoWindow = true;
        startInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        startInfo.Environment["DOTNET_NOLOGO"] = "1";
        return startInfo;
    }

    internal static string? Find(DataServerOptions options)
    {
        if (options.ServerPath is { Length: > 0 } explicitPath)
            return File.Exists(explicitPath) ? explicitPath : null;

        if (Environment.GetEnvironmentVariable(DataServerOptions.ExecutableEnvironmentVariable) is { Length: > 0 } fromEnvironment)
            return File.Exists(fromEnvironment) ? fromEnvironment : null;

        return Packaged(AppContext.BaseDirectory) ?? FindBuild(options.SearchRoots);
    }

    /// <summary>
    /// O servidor publicado com a IDE: em <c>data-server</c> ao lado do executável ou, no pacote <c>.app</c> do macOS,
    /// em <c>Contents/Resources/data-server</c> (o <c>codesign</c> não aceita pastas que não são código em
    /// <c>Contents/MacOS</c>).
    /// </summary>
    internal static string? Packaged(string baseDirectory) =>
        new[] { Path.Combine(baseDirectory, "data-server", FileName), Path.GetFullPath(Path.Combine(baseDirectory, "..", "Resources", "data-server", FileName)) }
            .FirstOrDefault(File.Exists);

    /// <summary>O build mais recente de <c>src/Csharp.Editor.Data.Server/bin/*/*/</c>, subindo a partir de cada raiz.</summary>
    internal static string? FindBuild(IEnumerable<string> roots)
    {
        foreach (var root in roots)
        {
            for (var directory = new DirectoryInfo(root); directory is not null; directory = directory.Parent)
            {
                var bin = new DirectoryInfo(Path.Combine(directory.FullName, "src", DataServerOptions.AssemblyName, "bin"));
                if (!bin.Exists)
                    continue;

                return bin.EnumerateFiles(FileName, SearchOption.AllDirectories)
                    .Where(file => !file.FullName.Contains($"{Path.DirectorySeparatorChar}publish{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                    .OrderByDescending(file => file.LastWriteTimeUtc)
                    .FirstOrDefault()?.FullName;
            }
        }

        return null;
    }
}