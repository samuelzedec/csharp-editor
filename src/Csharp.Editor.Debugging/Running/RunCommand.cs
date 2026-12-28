using Csharp.Editor.Core.Running;

namespace Csharp.Editor.Debugging.Running;

/// <summary>Programa, argumentos e pasta para executar uma configuração num PTY.</summary>
public sealed record RunCommand(string Program, IReadOnlyList<string> Arguments, string WorkingDirectory)
{
    /// <summary>
    /// <c>dotnet run</c> do projeto, sem build (a barra compila antes, para os erros irem ao painel
    /// Problemas), no target framework escolhido e com o perfil do <c>launchSettings.json</c>. Sem perfil,
    /// <c>--no-launch-profile</c>: o <c>dotnet run</c> pegaria o primeiro sozinho.
    /// </summary>
    public static RunCommand For(RunConfiguration configuration, string dotnet)
    {
        var project = configuration.Project.ProjectPath;
        List<string> arguments = ["run", "--project", project, "--no-build", "--framework", configuration.TargetFramework];
        if (configuration.Profile is { } profile)
            arguments.AddRange(["--launch-profile", profile.Name]);
        else
            arguments.Add("--no-launch-profile");

        return new RunCommand(dotnet, arguments, Path.GetDirectoryName(project)!);
    }
}