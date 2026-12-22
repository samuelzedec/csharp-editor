using System.IO.Pipes;

namespace Csharp.Editor.Protocol.Agent;

/// <summary>
/// Modo ponte do executável da IDE: o Claude Code só sabe iniciar servidores MCP como processo filho,
/// então este processo liga o stdin/stdout dele ao pipe da IDE que já está aberta. Só copia bytes.
/// </summary>
public static class AgentBridge
{
    public const string Argument = "--mcp-bridge";
    private const int ConnectTimeoutMilliseconds = 10_000;

    /// <summary>Nome aleatório; no Unix, caminho completo para não depender do <c>TMPDIR</c> do processo filho.</summary>
    public static string CreatePipeName()
    {
        var name = $"csharp-editor-{Guid.NewGuid():N}";
        return OperatingSystem.IsWindows() ? name : Path.Combine(Path.GetTempPath(), name);
    }

    public static async Task<int> RunAsync(string pipeName, Stream input, Stream output, CancellationToken cancellationToken)
    {
        await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(ConnectTimeoutMilliseconds, cancellationToken).ConfigureAwait(false);
            await Task.WhenAny(CopyAsync(input, pipe, cancellationToken), CopyAsync(pipe, output, cancellationToken)).ConfigureAwait(false);
            return 0;
        }
        catch (Exception exception) when (exception is TimeoutException or IOException or UnauthorizedAccessException)
        {
            await Console.Error.WriteLineAsync($"A IDE não respondeu: {exception.Message}").ConfigureAwait(false);
            return 1;
        }
    }

    private static async Task CopyAsync(Stream source, Stream destination, CancellationToken cancellationToken)
    {
        var buffer = new byte[64 * 1024];
        while (await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false) is var read and > 0)
        {
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}