using System.Diagnostics;

namespace Csharp.Editor.Testing.Cli;

/// <summary>Resultado de um comando <c>dotnet</c> já terminado.</summary>
internal sealed record DotnetCommandResult(int ExitCode, IReadOnlyList<string> Output);

/// <summary>Executa o <c>dotnet</c> em processo filho. Abstrai o processo para os testes.</summary>
internal interface IDotnetCli
{
    /// <summary>
    /// Roda <c>dotnet</c> com <paramref name="arguments"/>, entregando cada linha de stdout/stderr a
    /// <paramref name="onLine"/>. Cancelar encerra a árvore do processo e lança
    /// <see cref="OperationCanceledException"/>.
    /// </summary>
    Task<DotnetCommandResult> RunAsync(IReadOnlyList<string> arguments, string workingDirectory, Action<string>? onLine, CancellationToken cancellationToken);
}

internal sealed class DotnetCli(string executable = "dotnet") : IDotnetCli
{
    public async Task<DotnetCommandResult> RunAsync(IReadOnlyList<string> arguments, string workingDirectory, Action<string>? onLine, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(executable, arguments)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        info.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        info.Environment["DOTNET_NOLOGO"] = "1";
        info.Environment["MSBUILDTERMINALLOGGER"] = "off";

        using var process = Process.Start(info) ?? throw new InvalidOperationException($"Não foi possível iniciar '{executable}'.");
        List<string> output = [];
        var gate = new Lock();
        void Collect(string line)
        {
            lock (gate)
                output.Add(line);

            onLine?.Invoke(line);
        }

        var stdout = PumpAsync(process.StandardOutput, Collect);
        var stderr = PumpAsync(process.StandardError, Collect);
        await using var registration = cancellationToken.Register(() => Kill(process));
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        lock (gate)
            return new DotnetCommandResult(process.ExitCode, [.. output]);
    }

    private static async Task PumpAsync(StreamReader reader, Action<string> onLine)
    {
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            onLine(line);
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }
    }
}