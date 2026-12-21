namespace Csharp.Editor.Protocol.Roslyn;

public sealed class RoslynServerOptions
{
    public const string ExecutableEnvironmentVariable = "CSHARP_EDITOR_ROSLYN_SERVER";
    public const string ToolName = "roslyn-language-server";

    /// <summary>Pasta onde ficam <c>lsp-trace.log</c> e os logs do servidor.</summary>
    public required string LogsDirectory { get; init; }

    /// <summary>Pastas a partir das quais o manifesto <c>dotnet-tools.json</c> é procurado, subindo diretórios.</summary>
    public IReadOnlyList<string> ToolManifestSearchRoots { get; init; } = [AppContext.BaseDirectory, Environment.CurrentDirectory];

    public string LogLevel { get; init; } = "Information";

    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromSeconds(3);

    public IReadOnlyList<TimeSpan> RestartBackoff { get; init; } = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)];
}