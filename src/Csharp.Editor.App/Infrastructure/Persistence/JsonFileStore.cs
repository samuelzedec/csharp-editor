using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.App.Infrastructure.Persistence;

/// <summary>
/// Leitura e gravação de estado do usuário em JSON (source-generated), fora da UI thread.
/// A gravação é atômica: escreve num arquivo temporário ao lado e troca com <see cref="File.Move(string, string, bool)"/>.
/// Arquivo ausente ou corrompido devolve <c>null</c> (o chamador usa o padrão) e é registrado no log.
/// </summary>
internal sealed partial class JsonFileStore(ILogger<JsonFileStore> logger)
{
    public Task<T?> ReadAsync<T>(string path, JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken) where T : class =>
        Task.Run(async () =>
        {
            if (!File.Exists(path))
                return null;

            try
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, useAsync: true);
                return await JsonSerializer.DeserializeAsync(stream, typeInfo, cancellationToken);
            }
            catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
            {
                LogReadFailed(logger, path, exception);
                return null;
            }
        }, cancellationToken);

    public Task WriteAsync<T>(string path, T value, JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
                {
                    await JsonSerializer.SerializeAsync(stream, value, typeInfo, cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                }

                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }, cancellationToken);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Não foi possível ler {Path}; usando o padrão")]
    private static partial void LogReadFailed(ILogger logger, string path, Exception exception);
}