using System.Text.Json;
using System.Text.Json.Serialization;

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

    private async Task<TestProject?> EvaluateAsync(string projectPath, CancellationToken cancellationToken)
    {
        projectPath = RealPath.Of(projectPath);
        var properties = await QueryAsync(projectPath, targetFramework: null, cancellationToken).ConfigureAwait(false);
        if (properties is null)
            return null;

        // Multi-target: sem TargetFramework não há TargetPath; vale o primeiro framework da lista.
        if (Value(properties, "TargetPath").Length == 0 && Value(properties, "TargetFrameworks").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is [var first, ..])
            properties = await QueryAsync(projectPath, first, cancellationToken).ConfigureAwait(false) ?? properties;

        TestPlatform? platform = IsTrue(properties, "IsTestingPlatformApplication") ? TestPlatform.TestingPlatform
            : IsTrue(properties, "IsTestProject") ? TestPlatform.VSTest
            : null;
        if (platform is not { } chosen)
            return null;

        var targetPath = Value(properties, "TargetPath");
        if (targetPath.Length == 0)
        {
            LogNoTargetPath(_logger, projectPath);
            return null;
        }

        var name = Value(properties, "MSBuildProjectName") is { Length: > 0 } projectName ? projectName : Path.GetFileNameWithoutExtension(projectPath);
        return new TestProject(projectPath, name, targetPath, chosen);
    }

    private async Task<Dictionary<string, string>?> QueryAsync(string projectPath, string? targetFramework, CancellationToken cancellationToken)
    {
        List<string> arguments = ["msbuild", projectPath, .. Properties.Select(property => $"-getProperty:{property}")];
        if (targetFramework is not null)
            arguments.Add($"-p:TargetFramework={targetFramework}");

        var result = await _cli.RunAsync(arguments, Path.GetDirectoryName(Path.GetFullPath(projectPath))!, onLine: null, cancellationToken).ConfigureAwait(false);
        var output = string.Join('\n', result.Output);
        var start = output.IndexOf('{', StringComparison.Ordinal);
        var end = output.LastIndexOf('}');
        var json = start >= 0 && end > start ? output[start..(end + 1)] : output;
        if (result.ExitCode != 0)
        {
            LogEvaluationFailed(_logger, projectPath, result.ExitCode, output);
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(json, TestingCliJsonContext.Default.MsBuildPropertiesOutput)?.Properties;
        }
        catch (JsonException exception)
        {
            LogEvaluationFailed(_logger, projectPath, result.ExitCode, exception.Message);
            return null;
        }
    }

    private static string Value(Dictionary<string, string> properties, string name) => properties.GetValueOrDefault(name) ?? string.Empty;

    private static bool IsTrue(Dictionary<string, string> properties, string name) => string.Equals(Value(properties, name), "true", StringComparison.OrdinalIgnoreCase);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Não foi possível avaliar {ProjectPath} pelo MSBuild (saída {ExitCode}): {Output}")]
    private static partial void LogEvaluationFailed(ILogger logger, string projectPath, int exitCode, string output);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Projeto de teste {ProjectPath} sem TargetPath na avaliação do MSBuild; ignorado")]
    private static partial void LogNoTargetPath(ILogger logger, string projectPath);
}

internal sealed class MsBuildPropertiesOutput
{
    public Dictionary<string, string> Properties { get; init; } = [];
}

[JsonSerializable(typeof(MsBuildPropertiesOutput))]
internal sealed partial class TestingCliJsonContext : JsonSerializerContext;