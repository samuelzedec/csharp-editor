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

    /// <summary>Logs, trace do LSP e métricas (<c>logs/</c> do diretório de trabalho, ou a variável de ambiente).</summary>
    public string LogsDirectory { get; init; } =
        Environment.GetEnvironmentVariable(LogsEnvironmentVariable) is { Length: > 0 } logs
            ? logs
            : Path.Combine(Environment.CurrentDirectory, "logs");
}
