using System.ComponentModel;
using System.Diagnostics;

using Csharp.Editor.App.Features.Terminal;
using Csharp.Editor.Core.Common;

namespace Csharp.Editor.App.Features.Explorer;

/// <summary>Operações de arquivo do explorer (criar, renomear, mostrar no gerenciador de arquivos), sempre fora da UI thread.</summary>
internal static class ExplorerFiles
{
    private static readonly char[] Separators = ['/', '\\'];

    /// <summary>Confere o nome digitado para um item novo ou renomeado em <paramref name="directory"/>.</summary>
    /// <param name="current">Caminho atual de quem está sendo renomeado; trocar só maiúsculas e minúsculas é permitido.</param>
    public static Result<string> Validate(string directory, string name, string? current = null)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
            return Error.Validation("Digite um nome.", "explorer_name_empty");

        if (trimmed is "." or ".." || trimmed.IndexOfAny(Separators) >= 0 || trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return Error.Validation($"\"{trimmed}\" não é um nome válido de arquivo ou pasta.", "explorer_name_invalid");

        var path = Path.Combine(directory, trimmed);
        var sameItem = current is not null && string.Equals(Path.GetFullPath(current), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
        if (!sameItem && (File.Exists(path) || Directory.Exists(path)))
            return Error.Conflict($"Já existe {trimmed} nesta pasta.", "explorer_name_taken");

        return path;
    }

    public static Task<Result> CreateAsync(string path, bool isDirectory, CancellationToken cancellationToken) =>
        Task.Run(() => Attempt(path, () =>
        {
            if (isDirectory)
            {
                Directory.CreateDirectory(path);
                return;
            }

            using var _ = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        }), cancellationToken);

    public static Task<Result> MoveAsync(string from, string to, bool isDirectory, CancellationToken cancellationToken) =>
        Task.Run(() => Attempt(from, () =>
        {
            if (isDirectory)
                Directory.Move(from, to);
            else
                File.Move(from, to);
        }), cancellationToken);

    /// <summary>Mostra o item selecionado no Finder, no Explorador de Arquivos ou no gerenciador de arquivos.</summary>
    public static Task<Result> RevealAsync(string path, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            try
            {
                using var process = Process.Start(RevealCommand(ExternalTerminal.CurrentPlatform, path, Directory.Exists(path)));
                return process is null
                    ? Result.Fail(Error.Unavailable("Não foi possível abrir o gerenciador de arquivos.", "explorer_reveal_failed"))
                    : Result.Success();
            }
            catch (Win32Exception exception)
            {
                return Result.Fail(Error.Unavailable($"Não foi possível abrir o gerenciador de arquivos: {exception.Message}", "explorer_reveal_failed"));
            }
        }, cancellationToken);

    /// <summary>Nome do gerenciador de arquivos do sistema, para o texto do menu.</summary>
    public static string RevealTitle(TerminalPlatform platform) => platform switch
    {
        TerminalPlatform.MacOS => "Mostrar no Finder",
        TerminalPlatform.Windows => "Mostrar no Explorador de Arquivos",
        _ => "Abrir no gerenciador de arquivos",
    };

    /// <summary>Comando que seleciona <paramref name="path"/> no gerenciador de arquivos; no Linux abre a pasta que o contém.</summary>
    public static ProcessStartInfo RevealCommand(TerminalPlatform platform, string path, bool isDirectory)
    {
        var (fileName, arguments) = platform switch
        {
            TerminalPlatform.MacOS => ("open", (string[])["-R", path]),
            TerminalPlatform.Windows => ("explorer.exe", [$"/select,{path}"]),
            _ => ("xdg-open", [isDirectory ? path : Path.GetDirectoryName(path) ?? path]),
        };

        var start = new ProcessStartInfo(fileName) { UseShellExecute = false };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        return start;
    }

    private static Result Attempt(string path, Action action)
    {
        try
        {
            action();
            return Result.Success();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result.Fail(Error.Unavailable($"Não foi possível alterar {Path.GetFileName(path)}: {exception.Message}", "explorer_io_failed"));
        }
    }
}