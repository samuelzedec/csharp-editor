using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Testing;
using Csharp.Editor.Testing.Cli;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.Testing.Projects;

/// <summary>
/// Separa os projetos de teste de uma solução pela avaliação do MSBuild (<c>dotnet msbuild
/// -getProperty</c>), nunca lendo o <c>.csproj</c> (ADR-0005). MTP quando
/// <c>IsTestingPlatformApplication</c>; VSTest quando <c>IsTestProject</c>.
/// </summary>
public sealed partial class TestProjectLocator
{
    private const int MaxParallelEvaluations = 4;
    private static readonly string[] Properties = ["IsTestProject", "IsTestingPlatformApplication", "TargetPath", "TargetFrameworks", "MSBuildProjectName"];

    private readonly IDotnetCli _cli;
    private readonly ILogger _logger;

    public TestProjectLocator(ILogger<TestProjectLocator>? logger = null)
        : this(new DotnetCli(), logger)
    {
    }

    internal TestProjectLocator(IDotnetCli cli, ILogger<TestProjectLocator>? logger = null)
    {
        _cli = cli;
        _logger = logger ?? NullLogger<TestProjectLocator>.Instance;
    }

    /// <summary>
    /// Avalia cada projeto e devolve só os de teste, na ordem recebida. Um projeto que o MSBuild não
    /// consegue avaliar fica de fora, com aviso no log.
    /// </summary>
    public async Task<IReadOnlyList<TestProject>> FindAsync(IReadOnlyList<string> projectPaths, CancellationToken cancellationToken)
    {
        var found = new TestProject?[projectPaths.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, projectPaths.Count),
            new ParallelOptions { MaxDegreeOfParallelism = MaxParallelEvaluations, CancellationToken = cancellationToken },
            async (index, token) => found[index] = await EvaluateAsync(projectPaths[index], token).ConfigureAwait(false)).ConfigureAwait(false);

        return [.. found.OfType<TestProject>()];
    }

    /// <summary>
    /// Os projetos de teste de uma solução (<c>.sln</c> ou <c>.slnx</c>), na ordem da solução. A lista
    /// vem do <c>dotnet sln list</c>, não da leitura do arquivo.
    /// </summary>
    public async Task<Result<IReadOnlyList<TestProject>>> FindInSolutionAsync(string solutionPath, CancellationToken cancellationToken)
    {
        var fullPath = RealPath.Of(solutionPath);
        var directory = Path.GetDirectoryName(fullPath)!;
        var result = await _cli.RunAsync(["sln", fullPath, "list"], directory, onLine: null, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            return Error.Failure($"Não foi possível listar os projetos de {Path.GetFileName(fullPath)}: {string.Join('\n', result.Output)}", MsBuildProperties.EvaluationFailedCode);

        var projects = result.Output
            .SkipWhile(line => !line.StartsWith("---", StringComparison.Ordinal))
            .Skip(1)
            .Select(line => line.Trim())
            .Where(line => line.EndsWith("proj", StringComparison.OrdinalIgnoreCase))
            .Select(line => Path.GetFullPath(Path.Combine(directory, line.Replace('\\', Path.DirectorySeparatorChar))))
            .ToList();

        return Result<IReadOnlyList<TestProject>>.Success(await FindAsync(projects, cancellationToken).ConfigureAwait(false));
    }

    private async Task<TestProject?> EvaluateAsync(string projectPath, CancellationToken cancellationToken)
    {
        projectPath = RealPath.Of(projectPath);
        var properties = await QueryAsync(projectPath, targetFramework: null, cancellationToken).ConfigureAwait(false);
        if (properties is null)
            return null;

        // Multi-target: sem TargetFramework não há TargetPath; vale o primeiro framework da lista.
        if (properties.Value("TargetPath").Length == 0 && properties.Value("TargetFrameworks").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is [var first, ..])
            properties = await QueryAsync(projectPath, first, cancellationToken).ConfigureAwait(false) ?? properties;

        TestPlatform? platform = IsTrue(properties, "IsTestingPlatformApplication") ? TestPlatform.TestingPlatform
            : IsTrue(properties, "IsTestProject") ? TestPlatform.VSTest
            : null;
        if (platform is not { } chosen)
            return null;

        var targetPath = properties.Value("TargetPath");
        if (targetPath.Length == 0)
        {
            LogNoTargetPath(_logger, projectPath);
            return null;
        }

        var name = properties.Value("MSBuildProjectName") is { Length: > 0 } projectName ? projectName : Path.GetFileNameWithoutExtension(projectPath);
        return new TestProject(projectPath, name, targetPath, chosen);
    }

    private async Task<Dictionary<string, string>?> QueryAsync(string projectPath, string? targetFramework, CancellationToken cancellationToken)
    {
        var result = await MsBuildProperties.QueryAsync(_cli, projectPath, Properties, targetFramework, cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
        {
            LogEvaluationFailed(_logger, projectPath, result.Error.Message);
            return null;
        }

        return result.Value;
    }

    private static bool IsTrue(Dictionary<string, string> properties, string name) => string.Equals(properties.Value(name), "true", StringComparison.OrdinalIgnoreCase);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Não foi possível avaliar {ProjectPath} pelo MSBuild: {Reason}")]
    private static partial void LogEvaluationFailed(ILogger logger, string projectPath, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Projeto de teste {ProjectPath} sem TargetPath na avaliação do MSBuild; ignorado")]
    private static partial void LogNoTargetPath(ILogger logger, string projectPath);
}