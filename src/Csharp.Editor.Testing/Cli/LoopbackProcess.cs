using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Testing;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.Testing.Cli;

/// <summary>
/// Processo que conecta de volta numa porta de loopback que nós abrimos: o modo servidor do MTP e o
/// modo de design do <c>vstest.console</c> funcionam assim. A saída do processo vai só para o log; um
/// processo iniciado pelo debugger (<see cref="ITestHostLauncher"/>) escreve no terminal dele.
/// </summary>
internal static partial class LoopbackProcess
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Inicia o processo com a porta escolhida e espera ele conectar (ou sair, ou o tempo acabar).</summary>
    public static async Task<Result<(Process Process, TcpClient Client)>> LaunchAsync(
        string name,
        string executable,
        Func<int, IReadOnlyList<string>> arguments,
        string workingDirectory,
        ILogger logger,
        CancellationToken cancellationToken,
        ITestHostLauncher? debugger = null)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Process? process;
        if (debugger is not null)
        {
            var started = await debugger.StartAsync(
                new TestHostStart(executable, arguments(port), workingDirectory, new Dictionary<string, string>(StringComparer.Ordinal)),
                cancellationToken).ConfigureAwait(false);
            if (started.IsFailure)
                return started.Error;

            process = Attach(started.Value);
            if (process is null)
                return Error.Unavailable($"{name} saiu antes de conectar.", TestingCodes.ProcessFailed);
        }
        else
        {
            var info = new ProcessStartInfo(executable, arguments(port))
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };

            process = Process.Start(info);
            if (process is null)
                return Error.Unavailable($"Não foi possível iniciar {name}.", TestingCodes.ProcessFailed);

            _ = DrainAsync(process.StandardOutput, logger, name);
            _ = DrainAsync(process.StandardError, logger, name);
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ConnectTimeout);
            var accept = listener.AcceptTcpClientAsync(timeout.Token).AsTask();
            var exited = process.WaitForExitAsync(timeout.Token);
            if (await Task.WhenAny(accept, exited).ConfigureAwait(false) == accept)
                return (process, await accept.ConfigureAwait(false));

            cancellationToken.ThrowIfCancellationRequested();
            Kill(process);
            process.Dispose();
            return Error.Unavailable($"{name} saiu sem conectar.", TestingCodes.ProcessFailed);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            process.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
            return Error.Unavailable($"{name} não conectou a tempo.", TestingCodes.ProcessFailed);
        }
    }

    /// <summary>O processo que outro iniciou, pelo pid; <see langword="null"/> se já saiu.</summary>
    private static Process? Attach(int processId)
    {
        try
        {
            return Process.GetProcessById(processId);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public static void Kill(Process process)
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

    private static async Task DrainAsync(StreamReader reader, ILogger logger, string name)
    {
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
                LogProcessOutput(logger, name, line);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Saída de {Name}: {Line}")]
    private static partial void LogProcessOutput(ILogger logger, string name, string line);
}