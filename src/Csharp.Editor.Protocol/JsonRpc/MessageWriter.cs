using System.Buffers;
using System.Globalization;
using System.IO.Pipelines;
using System.Text;

namespace Csharp.Editor.Protocol.JsonRpc;

/// <summary>
/// Escreve mensagens com framing <c>Content-Length</c>, uma por vez e na ordem de chamada.
/// </summary>
internal sealed class MessageWriter(PipeWriter writer) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async ValueTask WriteAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var header = string.Create(CultureInfo.InvariantCulture, $"Content-Length: {payload.Length}\r\n\r\n");
            var headerBytes = writer.GetSpan(header.Length);
            var written = Encoding.ASCII.GetBytes(header, headerBytes);
            writer.Advance(written);
            writer.Write(payload.Span);

            var flush = await writer.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            if (flush.IsCompleted)
                throw new IOException("O canal de escrita JSON-RPC foi fechado.");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await writer.CompleteAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }
}
