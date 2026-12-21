using System.Buffers;
using System.Globalization;
using System.IO.Pipelines;
using System.Text;

namespace Csharp.Editor.Protocol.JsonRpc;

/// <summary>
/// Escreve mensagens com o framing escolhido, uma por vez e na ordem de chamada.
/// </summary>
internal sealed class MessageWriter(PipeWriter writer, MessageFraming framing = MessageFraming.ContentLength) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async ValueTask WriteAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (framing == MessageFraming.ContentLength)
                WriteHeader(payload.Length);

            writer.Write(payload.Span);
            if (framing == MessageFraming.Lines)
                writer.Write("\n"u8);

            var flush = await writer.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            if (flush.IsCompleted)
                throw new IOException("O canal de escrita JSON-RPC foi fechado.");
        }
        finally
        {
            _gate.Release();
        }
    }

    private void WriteHeader(int length)
    {
        var header = string.Create(CultureInfo.InvariantCulture, $"Content-Length: {length}\r\n\r\n");
        writer.Advance(Encoding.ASCII.GetBytes(header, writer.GetSpan(header.Length)));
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