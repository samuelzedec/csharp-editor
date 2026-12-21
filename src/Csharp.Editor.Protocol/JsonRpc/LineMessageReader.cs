using System.Buffers;
using System.IO.Pipelines;

namespace Csharp.Editor.Protocol.JsonRpc;

/// <summary>
/// Lê uma mensagem UTF-8 por linha, pulando linhas vazias. Retorna <see langword="null"/> quando o fluxo
/// termina.
/// </summary>
internal sealed class LineMessageReader(PipeReader reader) : IMessageReader
{
    private const int MaxLineBytes = 256 * 1024 * 1024;

    public async ValueTask<byte[]?> ReadAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var read = await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            var buffer = read.Buffer;

            if (buffer.PositionOf((byte)'\n') is { } newLine)
            {
                var line = Trim(buffer.Slice(0, newLine));
                reader.AdvanceTo(buffer.GetPosition(1, newLine));
                if (line.Length > 0)
                    return line;

                continue;
            }

            if (read.IsCompleted)
            {
                var last = Trim(buffer);
                reader.AdvanceTo(buffer.End);
                return last.Length > 0 ? last : null;
            }

            if (buffer.Length > MaxLineBytes)
                throw new InvalidDataException("Linha grande demais no fluxo de mensagens.");

            reader.AdvanceTo(buffer.Start, buffer.End);
        }
    }

    private static byte[] Trim(ReadOnlySequence<byte> line)
    {
        var bytes = line.ToArray();
        return bytes is [.., (byte)'\r'] ? bytes[..^1] : bytes;
    }
}