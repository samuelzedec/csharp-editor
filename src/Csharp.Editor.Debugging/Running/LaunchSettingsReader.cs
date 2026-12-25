using System.Text.Json;
using System.Text.Json.Serialization;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Running;

namespace Csharp.Editor.Debugging.Running;

/// <summary>
/// Lê os perfis <c>Project</c> do <c>Properties/launchSettings.json</c>. O arquivo não é do MSBuild
/// (quem o lê é o <c>dotnet run</c>), então a ADR-0005 não se aplica.
/// </summary>
internal static class LaunchSettingsReader
{
    public const string InvalidCode = "running.launch-settings-invalid";

    private const string ProjectCommand = "Project";

    public static string PathFor(string projectPath) =>
        Path.Combine(Path.GetDirectoryName(projectPath)!, "Properties", "launchSettings.json");

    /// <summary>Os perfis na ordem do arquivo. Sem arquivo, nenhum perfil.</summary>
    public static async Task<Result<IReadOnlyList<LaunchProfile>>> ReadAsync(string projectPath, CancellationToken cancellationToken)
    {
        var path = PathFor(projectPath);
        if (!File.Exists(path))
            return Result<IReadOnlyList<LaunchProfile>>.Success([]);

        try
        {
            await using var stream = File.OpenRead(path);
            var settings = await JsonSerializer.DeserializeAsync(stream, LaunchSettingsJsonContext.Default.LaunchSettingsFile, cancellationToken).ConfigureAwait(false);
            return Result<IReadOnlyList<LaunchProfile>>.Success(Profiles(settings));
        }
        catch (JsonException exception)
        {
            return Error.Validation($"{path} não é um launchSettings.json válido: {exception.Message}", InvalidCode);
        }
        catch (IOException exception)
        {
            return Error.Failure($"Não foi possível ler {path}: {exception.Message}", InvalidCode);
        }
    }

    internal static IReadOnlyList<LaunchProfile> Profiles(LaunchSettingsFile? settings) =>
    [
        .. (settings?.Profiles ?? [])
            .Where(entry => string.Equals(entry.Value.CommandName, ProjectCommand, StringComparison.OrdinalIgnoreCase))
            .Select(entry => new LaunchProfile(
                entry.Key,
                Blank(entry.Value.CommandLineArgs),
                entry.Value.EnvironmentVariables ?? new Dictionary<string, string>(StringComparer.Ordinal),
                Blank(entry.Value.ApplicationUrl))),
    ];

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}

internal sealed class LaunchSettingsFile
{
    public Dictionary<string, LaunchSettingsProfile>? Profiles { get; init; }
}

internal sealed class LaunchSettingsProfile
{
    public string? CommandName { get; init; }

    public string? CommandLineArgs { get; init; }

    public Dictionary<string, string>? EnvironmentVariables { get; init; }

    public string? ApplicationUrl { get; init; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(LaunchSettingsFile))]
internal sealed partial class LaunchSettingsJsonContext : JsonSerializerContext;