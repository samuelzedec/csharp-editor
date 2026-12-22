using System.Buffers;
using System.Text;

namespace Csharp.Editor.Testing.VSTest;

/// <summary>
/// Enquadramento do modo de design do <c>vstest.console</c>: cada mensagem é o texto JSON em UTF-8
/// precedido do tamanho em bytes como inteiro de 7 bits (o formato do <c>BinaryWriter.Write(string)</c>).
/// </summary>
internal static class VSTestFraming
{
    private const int MaxMessageBytes = 256 * 1024 * 1024;

    public static async Task WriteAsync(Stream stream, string message, CancellationToken cancellationToken)
    {
        var length = Encoding.UTF8.GetByteCount(message);
        var buffer = ArrayPool<byte>.Shared.Rent(length + 5);
        try
        {
            var offset = 0;
            var remaining = (uint)length;
            while (remaining >= 0x80)
            {
                buffer[offset++] = (byte)(remaining | 0x80);
                remaining >>= 7;
            }

            buffer[offset++] = (byte)remaining;
            offset += Encoding.UTF8.GetBytes(message, buffer.AsSpan(offset));
            await stream.WriteAsync(buffer.AsMemory(0, offset), cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Próxima mensagem, ou <see langword="null"/> se a conexão fechou entre mensagens.</summary>
    public static async Task<string?> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        var single = new byte[1];
        var length = 0;
        for (var shift = 0; ; shift += 7)
        {
            if (shift > 28)
                throw new InvalidDataException("Tamanho de mensagem inválido no protocolo do vstest.");

            if (await stream.ReadAsync(single, cancellationToken).ConfigureAwait(false) == 0)
            {
                return shift == 0 ? null : throw new EndOfStreamException("A conexão com o vstest fechou no meio de uma mensagem.");
            }

            length |= (single[0] & 0x7F) << shift;
            if ((single[0] & 0x80) == 0)
                break;
        }

        if (length is < 0 or > MaxMessageBytes)
            throw new InvalidDataException($"Mensagem de {length} bytes no protocolo do vstest.");

        var buffer = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            await stream.ReadExactlyAsync(buffer.AsMemory(0, length), cancellationToken).ConfigureAwait(false);
            return Encoding.UTF8.GetString(buffer, 0, length);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}