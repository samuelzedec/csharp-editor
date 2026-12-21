using Csharp.Editor.Core.Workspace;
using Csharp.Editor.Protocol.Lsp.Client;
using Csharp.Editor.Protocol.Roslyn;
using Csharp.Editor.Protocol.Tracing;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.IntegrationTests.Fixtures;

/// <summary>
/// Configuração do servidor compartilhada pela coleção: logs e trace numa pasta temporária, ferramenta
/// local resolvida a partir da raiz do repositório.
/// </summary>
public sealed class LanguageServerFixture : IDisposable
{
    public static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(180);

    public string LogsDirectory { get; } = Path.Combine(Path.GetTempPath(), "csharp-editor-tests", $"logs-{Guid.NewGuid():N}");

    public LanguageServerFixture()
    {
        Environment.SetEnvironmentVariable(FileProtocolTrace.EnvironmentVariable, "1");
        Directory.CreateDirectory(LogsDirectory);
    }

    public RoslynServerOptions Options => new()
    {
        LogsDirectory = LogsDirectory,
        ToolManifestSearchRoots = [RepositoryPaths.Root],
        RestartBackoff = [TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(800)],
    };

    public RoslynLanguageServerHost CreateHost(params ILanguageServerFeature[] features) =>
        new(Options, features, NullLoggerFactory.Instance);

    public string TraceTail(int lines = 40)
    {
        var path = Path.Combine(LogsDirectory, FileProtocolTrace.FileName);
        if (!File.Exists(path))
            return "(sem trace)";

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        var all = reader.ReadToEnd().Split('\n');
        return $"Trace ({path}):\n" + string.Join('\n', all.TakeLast(lines).Select(line => line.Length > 400 ? line[..400] + "…" : line));
    }

    public static async Task WaitForStatusAsync(ILanguageServerHost host, ServerStatus expected, CancellationToken cancellationToken)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnStatus(ServerStatus status)
        {
            if (status == expected)
                reached.TrySetResult();
        }

        host.StatusChanged += OnStatus;
        try
        {
            if (host.Status == expected)
                return;

            await reached.Task.WaitAsync(LoadTimeout, cancellationToken);
        }
        finally
        {
            host.StatusChanged -= OnStatus;
        }
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(FileProtocolTrace.EnvironmentVariable, null);
    }
}

[CollectionDefinition(Name)]
public sealed class LanguageServerCollection : ICollectionFixture<LanguageServerFixture>
{
    public const string Name = "roslyn-language-server";
}