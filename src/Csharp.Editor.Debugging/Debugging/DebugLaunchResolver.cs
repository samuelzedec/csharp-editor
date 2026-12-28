using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Running;
using Csharp.Editor.Protocol.Dotnet;

namespace Csharp.Editor.Debugging.Debugging;

/// <summary>
/// Monta o <see cref="DebugLaunch"/> de uma configuração de execução: a <c>TargetPath</c> e a
/// <c>RunWorkingDirectory</c> vêm do MSBuild (ADR-0005), argumentos e ambiente vêm do perfil.
/// </summary>
public sealed class DebugLaunchResolver(IDotnetCli cli)
{
    public const string NoProgramCode = "debug.no-program";

    private static readonly string[] Properties = ["TargetPath", "RunWorkingDirectory"];

    public async Task<Result<DebugLaunch>> ResolveAsync(RunConfiguration configuration, CancellationToken cancellationToken)
    {
        var evaluated = await MsBuildProperties.QueryAsync(cli, configuration.Project.ProjectPath, Properties, configuration.TargetFramework, cancellationToken).ConfigureAwait(false);
        if (evaluated.IsFailure)
            return evaluated.Error;

        var program = evaluated.Value.Value("TargetPath");
        if (program.Length == 0 || !File.Exists(program))
            return Error.NotFound($"O programa de {configuration.Project.Name} não foi encontrado ({program}); compile o projeto antes.", NoProgramCode);

        var projectDirectory = Path.GetDirectoryName(configuration.Project.ProjectPath)!;
        var workingDirectory = evaluated.Value.Value("RunWorkingDirectory") is { Length: > 0 } custom
            ? Path.GetFullPath(custom, projectDirectory)
            : projectDirectory;

        return For(configuration, program, workingDirectory);
    }

    /// <summary>Argumentos e ambiente do perfil; num projeto web, a <c>applicationUrl</c> vira <c>ASPNETCORE_URLS</c>, como no <c>dotnet run</c>.</summary>
    public static DebugLaunch For(RunConfiguration configuration, string program, string workingDirectory)
    {
        var profile = configuration.Profile;
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        if (profile?.ApplicationUrl is { Length: > 0 } urls)
            environment["ASPNETCORE_URLS"] = urls;

        foreach (var (name, value) in profile?.EnvironmentVariables ?? new Dictionary<string, string>())
            environment[name] = value;

        return new DebugLaunch(program, CommandLineArguments.Split(profile?.CommandLineArgs), workingDirectory, environment);
    }
}