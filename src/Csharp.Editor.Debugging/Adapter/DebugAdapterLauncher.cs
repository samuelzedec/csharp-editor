using System.Diagnostics;

using Csharp.Editor.Core.Common;

namespace Csharp.Editor.Debugging.Adapter;

/// <summary>Adaptador DAP aberto: os fluxos do stdio e o encerramento do processo.</summary>
public interface IDebugAdapterConnection : IAsyncDisposable
{
    Stream FromAdapter { get; }

    Stream ToAdapter { get; }
}

/// <summary>Sobe o adaptador de debug. Abstrai o processo para os testes.</summary>
public interface IDebugAdapterLauncher
{
    Task<Result<IDebugAdapterConnection>> StartAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Sobe o SharpDbg com o <c>dotnet</c> do ambiente (que a App trouxe do shell de login, ADR-0020):
/// <c>dotnet SharpDbg.Cli.dll --interpreter=vscode</c>, DAP pelo stdio.
/// </summary>
public sealed class SharpDbgLauncher(Func<string?>? locate = null, Func<string>? dotnet = null) : IDebugAdapterLauncher
{
    public const string NotFoundCode = "debug.adapter-not-found";
    public const string StartFailedCode = "debug.adapter-start-failed";

    public Task<Result<IDebugAdapterConnection>> StartAsync(CancellationToken cancellationToken)
    {
        if ((locate ?? SharpDbgLocator.Find)() is not { } adapter)
        {
            return Task.FromResult<Result<IDebugAdapterConnection>>(
                Error.NotFound($"O debugger (SharpDbg {SharpDbgLocator.Version}) não está junto da IDE nem no cache do NuGet.", NotFoundCode));
        }

        var info = new ProcessStartInfo((dotnet ?? Csharp.Editor.Protocol.Dotnet.DotnetHost.Find)())
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(adapter)!,
        };
        info.ArgumentList.Add(adapter);
        info.ArgumentList.Add("--interpreter=vscode");
        info.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";

        try
        {
            var process = Process.Start(info) ?? throw new InvalidOperationException("o processo não iniciou");
            return Task.FromResult<Result<IDebugAdapterConnection>>(new ProcessConnection(process));
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return Task.FromResult<Result<IDebugAdapterConnection>>(Error.Unavailable($"Não foi possível abrir o debugger: {exception.Message}", StartFailedCode));
        }
    }

    private sealed class ProcessConnection : IDebugAdapterConnection
    {
        private readonly Process _process;
        private readonly Task _stderr;

        public ProcessConnection(Process process)
        {
            _process = process;
            // O stderr do adaptador não é protocolo: é lido e descartado para o processo nunca travar no buffer cheio.
            _stderr = process.StandardError.ReadToEndAsync();
        }

        public Stream FromAdapter => _process.StandardOutput.BaseStream;

        public Stream ToAdapter => _process.StandardInput.BaseStream;

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (!_process.HasExited && !_process.WaitForExit(TimeSpan.FromSeconds(2)))
                    _process.Kill(entireProcessTree: true);

                await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            catch (InvalidOperationException)
            {
            }

            await _stderr.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            _process.Dispose();
        }
    }
}