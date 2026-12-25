namespace Csharp.Editor.Core.Running;

/// <summary>Projeto executável da solução (<c>Exe</c> ou <c>WinExe</c>, sem ser de teste), como o MSBuild o avaliou.</summary>
public sealed record RunnableProject(
    string Name,
    string ProjectPath,
    IReadOnlyList<string> TargetFrameworks,
    bool IsWeb,
    IReadOnlyList<LaunchProfile> Profiles);

/// <summary>Perfil <c>Project</c> do <c>Properties/launchSettings.json</c>.</summary>
public sealed record LaunchProfile(
    string Name,
    string? CommandLineArgs,
    IReadOnlyDictionary<string, string> EnvironmentVariables,
    string? ApplicationUrl);

/// <summary>O que a barra de execução guarda por solução: projeto, framework e perfil escolhidos.</summary>
public sealed record RunSelection(string ProjectPath, string TargetFramework, string? ProfileName);

/// <summary>Uma opção do seletor da barra de execução: um projeto, um framework e, se houver, um perfil.</summary>
public sealed record RunConfiguration(RunnableProject Project, string TargetFramework, LaunchProfile? Profile)
{
    public string DisplayName
    {
        get
        {
            var name = Project.TargetFrameworks.Count > 1 ? $"{Project.Name} ({TargetFramework})" : Project.Name;
            return Profile is null ? name : $"{name}: {Profile.Name}";
        }
    }

    public RunSelection Selection => new(Project.ProjectPath, TargetFramework, Profile?.Name);

    /// <summary>Uma configuração por projeto, framework e perfil, na ordem recebida. Projeto sem perfil ganha uma só.</summary>
    public static IReadOnlyList<RunConfiguration> From(IReadOnlyList<RunnableProject> projects) =>
    [
        .. from project in projects
           from framework in project.TargetFrameworks
           from profile in ProfilesOf(project)
           select new RunConfiguration(project, framework, profile),
    ];

    private static IEnumerable<LaunchProfile?> ProfilesOf(RunnableProject project) =>
        project.Profiles.Count > 0 ? [.. project.Profiles] : [null];

    /// <summary>A configuração salva, se ainda existir; senão, a primeira.</summary>
    public static RunConfiguration? Pick(IReadOnlyList<RunConfiguration> configurations, RunSelection? saved) =>
        configurations.FirstOrDefault(configuration => saved is not null && configuration.Selection == saved)
        ?? configurations.FirstOrDefault();
}