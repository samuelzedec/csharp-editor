using System.Text.RegularExpressions;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Diagnostics;

namespace Csharp.Editor.Protocol.Dotnet;

/// <summary>Progresso do build: quantos projetos já saíram e o último que terminou.</summary>
public sealed record BuildProgress(int CompletedProjects, string? LastProject);

/// <summary>
/// Fim de um build: <see cref="Result"/> com as linhas de erro quando ele falhou e os erros e avisos da
/// saída (compilador, MSBuild e NuGet), para o painel Problemas.
/// </summary>
public sealed record BuildReport(Result Result, IReadOnlyList<EditorDiagnostic> Diagnostics)
{
    [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Result.IsSuccess;

    [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(true, nameof(Error))]
    public bool IsFailure => Result.IsFailure;

    public Error? Error => Result.Error;
}

/// <summary>
/// Compila a solução (ou um projeto) com <c>dotnet build</c> em processo filho: antes de descobrir ou
/// executar testes e no Compilar e Executar da barra. O MSBuild decide tudo (ADR-0005).
/// </summary>
public sealed partial class SolutionBuilder
{
    /// <summary>Código do erro quando o build falha.</summary>
    public const string BuildFailedCode = "dotnet.build-failed";

    private const int MaxReportedErrors = 20;

    private readonly IDotnetCli _cli;

    public SolutionBuilder()
        : this(new DotnetCli())
    {
    }

    public SolutionBuilder(IDotnetCli cli) => _cli = cli;

    /// <summary>
    /// Compila <paramref name="path"/>. Falha de compilação vira <see cref="BuildReport.Result"/> com as
    /// linhas de erro do MSBuild na mensagem; os diagnostics vêm nos dois casos.
    /// </summary>
    public async Task<BuildReport> BuildAsync(string path, Action<BuildProgress>? onProgress, CancellationToken cancellationToken)
    {
        // O mesmo projeto pode sair duas vezes (caminhos diferentes por link simbólico): conta pelo nome.
        HashSet<string> completed = new(StringComparer.Ordinal);
        var fullPath = RealPath.Of(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        var result = await _cli.RunAsync(
            ["build", fullPath, "-nologo", "-v:minimal"],
            directory,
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

        var diagnostics = MsBuildDiagnostics.ParseAll(result.Output, directory);
        if (result.ExitCode == 0)
            return new BuildReport(Result.Success(), diagnostics);

        var errors = result.Output.Where(line => ErrorLine().IsMatch(line)).Distinct(StringComparer.Ordinal).Take(MaxReportedErrors).ToList();
        var detail = errors.Count > 0 ? string.Join('\n', errors) : string.Join('\n', result.Output.TakeLast(MaxReportedErrors));
        return new BuildReport(Error.Failure($"O build falhou:\n{detail}", BuildFailedCode), diagnostics);
    }

    /// <summary>Linha do MSBuild em <c>-v:minimal</c> quando um projeto termina: <c>  Nome -> caminho</c>.</summary>
    [GeneratedRegex(@"^\s+(?<project>[^\s].*?) -> .+$")]
    private static partial Regex ProjectOutputLine();

    [GeneratedRegex(@"\berror [A-Z]+[0-9]+\s*:")]
    private static partial Regex ErrorLine();
}