namespace Csharp.Editor.App.Infrastructure;

internal sealed class AppPaths
{
    public const string LogsEnvironmentVariable = "CSHARP_EDITOR_LOGS";
    public const string DataEnvironmentVariable = "CSHARP_EDITOR_DATA";

    /// <summary>Configurações e estado do usuário (<c>recent.json</c>, <c>settings.json</c>).</summary>
    public string UserDataDirectory { get; init; } =
        Environment.GetEnvironmentVariable(DataEnvironmentVariable) is { Length: > 0 } data
            ? data
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Csharp.Editor");

    /// <summary>
    /// Logs, trace do LSP e métricas: a variável de ambiente; senão <c>logs/</c> do diretório de trabalho;
    /// senão, quando ele não aceita escrita (aberto pelo Finder, com diretório de trabalho <c>/</c>), a
    /// pasta de logs do usuário.
    /// </summary>
    public string LogsDirectory { get; init; } = ResolveLogsDirectory(
        Environment.GetEnvironmentVariable(LogsEnvironmentVariable),
        Environment.CurrentDirectory,
        UserLogsDirectory());

    internal static string ResolveLogsDirectory(string? fromEnvironment, string workingDirectory, string userLogsDirectory)
    {
        if (fromEnvironment is { Length: > 0 })
            return fromEnvironment;

        var local = Path.Combine(workingDirectory, "logs");
        try
        {
            Directory.CreateDirectory(local);
            return local;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            return userLogsDirectory;
        }
    }

    private static string UserLogsDirectory() =>
        OperatingSystem.IsMacOS()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Logs", "Csharp.Editor")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Csharp.Editor", "logs");
}