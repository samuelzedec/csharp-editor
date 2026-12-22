using System.Text.Json;
using System.Text.Json.Serialization;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Testing.Cli;

namespace Csharp.Editor.Testing.Projects;

/// <summary>Propriedades avaliadas pelo MSBuild (<c>dotnet msbuild -getProperty</c>), nunca lidas do arquivo (ADR-0005).</summary>
internal static class MsBuildProperties
{
    public const string EvaluationFailedCode = "testing.evaluation-failed";

    public static async Task<Result<Dictionary<string, string>>> QueryAsync(
        IDotnetCli cli,
        string projectPath,
        IReadOnlyList<string> properties,
        string? targetFramework,
        CancellationToken cancellationToken)
    {
        List<string> arguments = ["msbuild", projectPath, .. properties.Select(property => $"-getProperty:{property}")];
        if (targetFramework is not null)
            arguments.Add($"-p:TargetFramework={targetFramework}");

        var result = await cli.RunAsync(arguments, Path.GetDirectoryName(Path.GetFullPath(projectPath))!, onLine: null, cancellationToken).ConfigureAwait(false);
        var output = string.Join('\n', result.Output);
        if (result.ExitCode != 0)
            return Error.Failure($"O MSBuild não avaliou {projectPath} (saída {result.ExitCode}): {output}", EvaluationFailedCode);

        // Uma propriedade só sai como texto puro; duas ou mais, como JSON, às vezes com avisos em volta.
        if (properties.Count == 1)
            return new Dictionary<string, string>(StringComparer.Ordinal) { [properties[0]] = output.Trim() };

        var start = output.IndexOf('{', StringComparison.Ordinal);
        var end = output.LastIndexOf('}');
        var json = start >= 0 && end > start ? output[start..(end + 1)] : output;
        try
        {
            return JsonSerializer.Deserialize(json, MsBuildJsonContext.Default.MsBuildPropertiesOutput)?.Properties ?? [];
        }
        catch (JsonException exception)
        {
            return Error.Failure($"Saída inesperada do MSBuild para {projectPath}: {exception.Message}", EvaluationFailedCode);
        }
    }

    public static string Value(this Dictionary<string, string> properties, string name) => properties.GetValueOrDefault(name) ?? string.Empty;
}

internal sealed class MsBuildPropertiesOutput
{
    public Dictionary<string, string> Properties { get; init; } = [];
}

[JsonSerializable(typeof(MsBuildPropertiesOutput))]
internal sealed partial class MsBuildJsonContext : JsonSerializerContext;