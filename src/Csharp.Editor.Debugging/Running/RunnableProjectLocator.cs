using Csharp.Editor.Core.Running;
using Csharp.Editor.Protocol.Dotnet;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.Debugging.Running;

/// <summary>Acha os projetos executáveis de uma solução. Abstrai o MSBuild para os testes da App.</summary>
public interface IRunnableProjectLocator
{
    /// <summary>
    /// Os executáveis da solução, na ordem do <c>dotnet sln list</c> (alfabética); sem solução, os de <paramref name="projectPaths"/>.
    /// Um projeto que o MSBuild não avalia fica de fora, com aviso no log.
    /// </summary>
    Task<IReadOnlyList<RunnableProject>> FindAsync(string? solutionPath, IReadOnlyList<string> projectPaths, CancellationToken cancellationToken);
}

/// <summary>
/// Acha os projetos executáveis pela avaliação do MSBuild (<c>dotnet msbuild -getProperty</c>), nunca
/// lendo o <c>.csproj</c> (ADR-0005): <c>OutputType</c> <c>Exe</c> ou <c>WinExe</c>, fora os de teste.
/// </summary>
public sealed partial class RunnableProjectLocator : IRunnableProjectLocator
{
    private const int MaxParallelEvaluations = 4;

    private static readonly string[] Properties =
        ["OutputType", "IsTestProject", "IsTestingPlatformApplication", "TargetFramework", "TargetFrameworks", "MSBuildProjectName", "UsingMicrosoftNETSdkWeb"];

    private readonly IDotnetCli _cli;
    private readonly ILogger _logger;

    public RunnableProjectLocator(ILogger<RunnableProjectLocator>? logger = null)
        : this(new DotnetCli(), logger)
    {
    }

    internal RunnableProjectLocator(IDotnetCli cli, ILogger<RunnableProjectLocator>? logger = null)
    {
        _cli = cli;
        _logger = logger ?? NullLogger<RunnableProjectLocator>.Instance;
    }

    public async Task<IReadOnlyList<RunnableProject>> FindAsync(string? solutionPath, IReadOnlyList<string> projectPaths, CancellationToken cancellationToken)
    {
        var paths = projectPaths;
        if (solutionPath is not null)
        {
            var listed = await SolutionProjects.ListAsync(_cli, solutionPath, cancellationToken).ConfigureAwait(false);
            if (listed.IsFailure)
            {
                LogSolutionFailed(_logger, solutionPath, listed.Error.Message);
                return [];
            }

            paths = listed.Value;
        }

        var found = new RunnableProject?[paths.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, paths.Count),
            new ParallelOptions { MaxDegreeOfParallelism = MaxParallelEvaluations, CancellationToken = cancellationToken },
            async (index, token) => found[index] = await EvaluateAsync(paths[index], token).ConfigureAwait(false)).ConfigureAwait(false);

        return [.. found.OfType<RunnableProject>()];
    }

    private async Task<RunnableProject?> EvaluateAsync(string projectPath, CancellationToken cancellationToken)
    {
        projectPath = RealPath.Of(projectPath);
        var evaluated = await MsBuildProperties.QueryAsync(_cli, projectPath, Properties, targetFramework: null, cancellationToken).ConfigureAwait(false);
        if (evaluated.IsFailure)
        {
            LogEvaluationFailed(_logger, projectPath, evaluated.Error.Message);
            return null;
        }

        var properties = evaluated.Value;
        if (properties.Value("OutputType") is not ("Exe" or "WinExe") || IsTrue(properties, "IsTestProject") || IsTrue(properties, "IsTestingPlatformApplication"))
            return null;

        IReadOnlyList<string> frameworks = properties.Value("TargetFramework") is { Length: > 0 } single
            ? [single]
            : properties.Value("TargetFrameworks").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (frameworks.Count == 0)
            return null;

        var profiles = await LaunchSettingsReader.ReadAsync(projectPath, cancellationToken).ConfigureAwait(false);
        if (profiles.IsFailure)
            LogLaunchSettingsInvalid(_logger, projectPath, profiles.Error.Message);

        var name = properties.Value("MSBuildProjectName") is { Length: > 0 } projectName ? projectName : Path.GetFileNameWithoutExtension(projectPath);
        return new RunnableProject(name, projectPath, frameworks, IsTrue(properties, "UsingMicrosoftNETSdkWeb"), profiles.IsSuccess ? profiles.Value : []);
    }

    private static bool IsTrue(Dictionary<string, string> properties, string name) =>
        string.Equals(properties.Value(name), "true", StringComparison.OrdinalIgnoreCase);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Não foi possível listar os projetos de {SolutionPath}: {Reason}")]
    private static partial void LogSolutionFailed(ILogger logger, string solutionPath, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Não foi possível avaliar {ProjectPath} pelo MSBuild: {Reason}")]
    private static partial void LogEvaluationFailed(ILogger logger, string projectPath, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "launchSettings.json de {ProjectPath} ignorado: {Reason}")]
    private static partial void LogLaunchSettingsInvalid(ILogger logger, string projectPath, string reason);
}