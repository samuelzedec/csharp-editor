using System.Globalization;
using System.Text;
using System.Threading.Channels;

namespace Csharp.Editor.Protocol.Tracing;

/// <summary>
/// Grava o tráfego bruto em arquivo, em background, sem bloquear quem envia ou recebe.
/// </summary>
public sealed class FileProtocolTrace : IProtocolTrace, IAsyncDisposable
{
    public const string EnvironmentVariable = "CSHARP_EDITOR_LSP_TRACE";
    public const string FileName = "lsp-trace.log";

    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task _writer;

    public string FilePath { get; }

    public FileProtocolTrace(string filePath)
    {
        FilePath = filePath;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
        _writer = WriteLoopAsync();
    }

    public static IProtocolTrace FromEnvironment(string logsDirectory, string fileName = FileName) =>
        Environment.GetEnvironmentVariable(EnvironmentVariable) is "1" or "true"
            ? new FileProtocolTrace(Path.Combine(logsDirectory, fileName))
            : NullProtocolTrace.Instance;

    public bool IsEnabled => true;

    public void Sent(ReadOnlySpan<byte> payload) => Enqueue("-->", payload);

    public void Received(ReadOnlySpan<byte> payload) => Enqueue("<--", payload);

    private void Enqueue(string direction, ReadOnlySpan<byte> payload)
    {
        var time = DateTimeOffset.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
        _lines.Writer.TryWrite($"[{time}] {direction} {Encoding.UTF8.GetString(payload)}");
    }

    private async Task WriteLoopAsync()
    {
        await using var stream = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 4096, useAsync: true);
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        while (await _lines.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            while (_lines.Reader.TryRead(out var line))
                await writer.WriteLineAsync(line).ConfigureAwait(false);

            await writer.FlushAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _lines.Writer.TryComplete();
        await _writer.ConfigureAwait(false);
    }
}