using System.ComponentModel;
using System.Diagnostics;

using Csharp.Editor.Core.Common;

namespace Csharp.Editor.App.Features.Terminal;

internal enum TerminalPlatform
{
    MacOS,
    Windows,
    Linux,
}

/// <summary>
/// Abre o terminal externo do sistema numa pasta (comando <c>terminal.openExternal</c>).
/// Tenta os candidatos na ordem, sem shell intermediário (argumentos em <see cref="ProcessStartInfo.ArgumentList"/>).
/// </summary>
internal sealed class ExternalTerminal
{
    /// <summary>App de terminal escolhido pelo usuário; <c>null</c> usa o padrão do sistema. Vira configuração no painel.</summary>
    public string? Application { get; set; }

    public static TerminalPlatform CurrentPlatform =>
        OperatingSystem.IsMacOS() ? TerminalPlatform.MacOS : OperatingSystem.IsWindows() ? TerminalPlatform.Windows : TerminalPlatform.Linux;

    public Task<Result> OpenAsync(string directory, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            if (!Directory.Exists(directory))
                return Result.Fail(Error.NotFound($"Pasta não encontrada: {directory}", "terminal_directory_not_found"));

            foreach (var candidate in Candidates(CurrentPlatform, Application, directory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    using var process = Process.Start(candidate);
                    if (process is not null)
                        return Result.Success();
                }
                catch (Win32Exception)
                {
                }
            }

            return Result.Fail(Error.Unavailable("Nenhum terminal encontrado. Configure o app de terminal nas configurações.", "terminal_not_found"));
        }, cancellationToken);

    /// <summary>Formas de abrir o terminal em <paramref name="directory"/>, da preferida ao último recurso.</summary>
    public static IReadOnlyList<ProcessStartInfo> Candidates(TerminalPlatform platform, string? application, string directory)
    {
        var custom = string.IsNullOrWhiteSpace(application) ? null : application.Trim();
        return platform switch
        {
            TerminalPlatform.MacOS => [Start("open", directory, "-a", custom ?? "Terminal", directory)],
            TerminalPlatform.Windows => custom is not null
                ? [Start(custom, directory)]
                : [Start("wt", directory, "-d", directory), Start("pwsh", directory), Start("powershell", directory), Start("cmd", directory)],
            _ => custom is not null
                ? [Start(custom, directory)]
                :
                [
                    Start("x-terminal-emulator", directory),
                    Start("gnome-terminal", directory, $"--working-directory={directory}"),
                    Start("konsole", directory, "--workdir", directory),
                ],
        };
    }

    private static ProcessStartInfo Start(string fileName, string directory, params string[] arguments)
    {
        var info = new ProcessStartInfo(fileName) { WorkingDirectory = directory, UseShellExecute = false };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);

        return info;
    }
}