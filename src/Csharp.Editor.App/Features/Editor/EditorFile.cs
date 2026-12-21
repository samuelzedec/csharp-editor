using System.Text;

using Csharp.Editor.Core.Common;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>Conteúdo de um arquivo lido do disco, com a codificação detectada (para salvar igual).</summary>
internal sealed record EditorFileContent(string Text, Encoding Encoding);

/// <summary>Leitura e gravação de arquivos do editor, sempre fora da UI thread.</summary>
internal static class EditorFile
{
    public const long MaxSizeBytes = 20 * 1024 * 1024;

    public static Task<Result<EditorFileContent>> ReadAsync(string path, CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                return Result<EditorFileContent>.Fail(Error.NotFound($"Arquivo não encontrado: {path}", "editor_file_not_found"));

            if (info.Length > MaxSizeBytes)
                return Result<EditorFileContent>.Fail(Error.Validation($"Arquivo grande demais para o editor ({info.Length / (1024 * 1024)} MB).", "editor_file_too_large"));

            using var reader = new StreamReader(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), detectEncodingFromByteOrderMarks: true);
            var text = await reader.ReadToEndAsync(cancellationToken);
            if (text.AsSpan(0, Math.Min(text.Length, 8000)).Contains('\0'))
                return Result<EditorFileContent>.Fail(Error.Validation("Arquivo binário não pode ser aberto no editor.", "editor_file_binary"));

            return Result<EditorFileContent>.Success(new EditorFileContent(text, reader.CurrentEncoding));
        }, cancellationToken);

    /// <summary>Grava de forma atômica (temporário ao lado + troca), mantendo a codificação original.</summary>
    public static Task WriteAsync(string path, string text, Encoding encoding, CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                await File.WriteAllTextAsync(temporary, text, encoding, cancellationToken);
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }, cancellationToken);
}