using System.Text.RegularExpressions;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Testing.Cli;

namespace Csharp.Editor.Testing.Projects;

/// <summary>Progresso do build: quantos projetos já saíram e o último que terminou.</summary>
public sealed record BuildProgress(int CompletedProjects, string? LastProject);

/// <summary>
/// Compila a solução (ou um projeto) com <c>dotnet build</c> em processo filho antes de descobrir ou
/// executar testes. O MSBuild decide tudo (ADR-0005).
/// </summary>
public sealed partial class SolutionBuilder
{
    /// <summary>Código do erro quando o build falha.</summary>
    public const string BuildFailedCode = "testing.build-failed";

    private const int MaxReportedErrors = 20;

    private readonly IDotnetCli _cli;

    public SolutionBuilder()
        : this(new DotnetCli())
    {
    }

    internal SolutionBuilder(IDotnetCli cli) => _cli = cli;

    /// <summary>
    /// Compila <paramref name="path"/>. Falha de compilação vira <see cref="Result"/> com as linhas de
    /// erro do MSBuild na mensagem.
    /// </summary>
    public async Task<Result> BuildAsync(string path, Action<BuildProgress>? onProgress, CancellationToken cancellationToken)
    {
        // O mesmo projeto pode sair duas vezes (caminhos diferentes por link simbólico): conta pelo nome.
        HashSet<string> completed = new(StringComparer.Ordinal);
        var fullPath = Path.GetFullPath(path);
        var result = await _cli.RunAsync(
            ["build", fullPath, "-nologo", "-v:minimal"],
            Path.GetDirectoryName(fullPath)!,
            line =>
            {
                if (ProjectOutputLine().Match(line) is not { Success: true } match)
                    return;

                var project = match.Groups["project"].Value;
                int count;
                lock (completed)
                {
                    if (!completed.Add(project))
                        return;

                    count = completed.Count;
                }

                onProgress?.Invoke(new BuildProgress(count, project));
            },
            cancellationToken).ConfigureAwait(false);

        if (result.ExitCode == 0)
            return Result.Success();

        var errors = result.Output.Where(line => ErrorLine().IsMatch(line)).Distinct(StringComparer.Ordinal).Take(MaxReportedErrors).ToList();
        var detail = errors.Count > 0 ? string.Join('\n', errors) : string.Join('\n', result.Output.TakeLast(MaxReportedErrors));
        return Error.Failure($"O build falhou:\n{detail}", BuildFailedCode);
    }

    /// <summary>Linha do MSBuild em <c>-v:minimal</c> quando um projeto termina: <c>  Nome -> caminho</c>.</summary>
    [GeneratedRegex(@"^\s+(?<project>[^\s].*?) -> .+$")]
    private static partial Regex ProjectOutputLine();

    [GeneratedRegex(@"\berror [A-Z]+[0-9]+\s*:")]
    private static partial Regex ErrorLine();
}