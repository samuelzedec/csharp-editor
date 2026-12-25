using Csharp.Editor.Core.Common;

namespace Csharp.Editor.Protocol.Dotnet;

/// <summary>Os projetos de uma solução pelo <c>dotnet sln list</c>, nunca pela leitura do arquivo (ADR-0005).</summary>
public static class SolutionProjects
{
    /// <summary>
    /// Caminhos absolutos, com links resolvidos, dos projetos de <paramref name="solutionPath"/>
    /// (<c>.sln</c> ou <c>.slnx</c>), na ordem em que o <c>dotnet sln list</c> devolve (alfabética).
    /// </summary>
    public static async Task<Result<IReadOnlyList<string>>> ListAsync(IDotnetCli cli, string solutionPath, CancellationToken cancellationToken)
    {
        var fullPath = RealPath.Of(solutionPath);
        var directory = Path.GetDirectoryName(fullPath)!;
        var result = await cli.RunAsync(["sln", fullPath, "list"], directory, onLine: null, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            return Error.Failure($"Não foi possível listar os projetos de {Path.GetFileName(fullPath)}: {string.Join('\n', result.Output)}", MsBuildProperties.EvaluationFailedCode);

        return Result<IReadOnlyList<string>>.Success(result.Output
            .SkipWhile(line => !line.StartsWith("---", StringComparison.Ordinal))
            .Skip(1)
            .Select(line => line.Trim())
            .Where(line => line.EndsWith("proj", StringComparison.OrdinalIgnoreCase))
            .Select(line => Path.GetFullPath(Path.Combine(directory, line.Replace('\\', Path.DirectorySeparatorChar))))
            .ToList());
    }
}