using System.Buffers;
using System.Buffers.Text;
using System.IO.Pipelines;

namespace Csharp.Editor.Protocol.JsonRpc;

/// <summary>
/// Lê mensagens com framing <c>Content-Length</c> (cabeçalhos ASCII separados por CRLF, linha vazia,
/// corpo UTF-8). Retorna <see langword="null"/> quando o fluxo termina.
/// </summary>
internal sealed class MessageReader(PipeReader reader) : IMessageReader
{
    private const int MaxHeaderBytes = 4 * 1024;
    private const int MaxContentLength = 256 * 1024 * 1024;

    private static ReadOnlySpan<byte> HeaderTerminator => "\r\n\r\n"u8;
    private static ReadOnlySpan<byte> ContentLengthName => "content-length"u8;

    public async ValueTask<byte[]?> ReadAsync(CancellationToken cancellationToken)
    {
        int? contentLength = null;

        while (true)
        {
            var read = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            var buffer = read.Buffer;

            if (contentLength is null && TryReadHeaders(ref buffer, out var length))
                contentLength = length;

            if (contentLength is { } size && buffer.Length >= size)
            {
                var payload = buffer.Slice(0, size).ToArray();
                reader.AdvanceTo(buffer.GetPosition(size));
                return payload;
            }

            if (read.IsCompleted)
            {
                if (buffer.Length > 0 || contentLength is not null)
                    throw new InvalidDataException("O fluxo terminou no meio de uma mensagem JSON-RPC.");

                return null;
            }

            reader.AdvanceTo(buffer.Start, buffer.End);
        }
    }

    private static bool TryReadHeaders(ref ReadOnlySequence<byte> buffer, out int contentLength)
    {
        contentLength = 0;
        var sequenceReader = new SequenceReader<byte>(buffer);
        if (!sequenceReader.TryReadTo(out ReadOnlySequence<byte> headers, HeaderTerminator))
        {
            if (buffer.Length > MaxHeaderBytes)
                throw new InvalidDataException("Cabeçalho JSON-RPC grande demais ou sem terminador.");

            return false;
        }

        contentLength = ParseContentLength(headers);
        buffer = buffer.Slice(sequenceReader.Position);
        return true;
    }

    private static int ParseContentLength(ReadOnlySequence<byte> headers)
    {
        Span<byte> lower = stackalloc byte[MaxHeaderBytes];
        if (headers.Length > MaxHeaderBytes)
            throw new InvalidDataException("Cabeçalho JSON-RPC grande demais.");

        var text = lower[..(int)headers.Length];
        headers.CopyTo(text);

        foreach (var range in text.Split("\r\n"u8))
        {
            var line = text[range];
            var colon = line.IndexOf((byte)':');
            if (colon < 0)
                throw new InvalidDataException("Linha de cabeçalho JSON-RPC sem ':'.");

            var name = line[..colon].Trim((byte)' ');
            if (!System.Text.Ascii.EqualsIgnoreCase(name, ContentLengthName))
                continue;

            var value = line[(colon + 1)..].Trim((byte)' ');
            if (!Utf8Parser.TryParse(value, out int length, out var consumed) || consumed != value.Length
                || length < 0 || length > MaxContentLength)
                throw new InvalidDataException("Content-Length inválido.");

            return length;
        }

        throw new InvalidDataException("Mensagem JSON-RPC sem Content-Length.");
    }
}