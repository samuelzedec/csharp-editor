using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

using Csharp.Editor.Core.Agent;
using Csharp.Editor.Core.Common;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.Protocol.Agent;

/// <summary>Processo do Claude Code visto pela conversa: três fluxos e um fim.</summary>
internal interface IClaudeProcess : IAsyncDisposable
{
    Stream Input { get; }
    Stream Output { get; }

    /// <summary>Pede para encerrar o turno em andamento. O processo termina logo depois.</summary>
    void Interrupt();

    /// <summary>Espera o processo terminar e devolve o código e o fim do stderr.</summary>
    Task<(int? ExitCode, string? Detail)> WaitForExitAsync();
}

internal interface IClaudeLauncher
{
    /// <summary>Confere se há uma conta conectada, antes da primeira conversa.</summary>
    Task<Result> CheckAccountAsync(CancellationToken cancellationToken);

    /// <param name="model">Modelo escolhido na conversa; nulo fica no da criação da sessão.</param>
    /// <param name="effort">Esforço escolhido na conversa; nulo fica no da criação da sessão.</param>
    Result<IClaudeProcess> Start(string workingDirectory, string? resumeSessionId, string? model, string? effort);
}

internal sealed class ClaudeLauncher(ClaudeOptions options, AgentSessionOptions session, Mcp.McpServer tools, ILogger logger) : IClaudeLauncher
{
    private static readonly TimeSpan AccountTimeout = TimeSpan.FromSeconds(10);

    public async Task<Result> CheckAccountAsync(CancellationToken cancellationToken)
    {
        var executable = await Task.Run(() => ClaudeLocator.Find(session.Command), cancellationToken).ConfigureAwait(false);
        if (executable.IsFailure)
            return executable.Error;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(AccountTimeout);
        try
        {
            using var process = Process.Start(ClaudeCommand.CreateAccountStatus(executable.Value))!;
            process.StandardInput.Close();
            _ = process.StandardError.ReadToEndAsync(timeout.Token);
            var output = await process.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
            return IsLoggedOut(output)
                ? Error.Unavailable($"O Claude Code não está conectado a nenhuma conta. Rode '{Path.GetFileNameWithoutExtension(executable.Value)}' no terminal e entre com a sua.", ClaudeCodes.NotLoggedIn)
                : Result.Success();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Result.Success();
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return Error.Unavailable($"Não foi possível executar o Claude Code: {exception.Message}", ClaudeCodes.StartFailed);
        }
    }

    /// <summary>Só uma resposta clara de "desconectado" bloqueia: formato novo deixa a conversa tentar.</summary>
    internal static bool IsLoggedOut(string status)
    {
        try
        {
            using var document = JsonDocument.Parse(status);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("loggedIn", out var loggedIn)
                && loggedIn.ValueKind == JsonValueKind.False;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public Result<IClaudeProcess> Start(string workingDirectory, string? resumeSessionId, string? model, string? effort)
    {
        var chosen = session with { Model = model ?? session.Model, Effort = effort ?? session.Effort };
        var executable = ClaudeLocator.Find(session.Command);
        if (executable.IsFailure)
            return executable.Error;

        tools.Start();
        var allowed = tools.Tools.Where(tool => tool.IsReadOnly).Select(tool => tool.Name).ToList();
        var startInfo = ClaudeCommand.CreateConversation(executable.Value, options, chosen, workingDirectory, tools.PipeName, allowed, resumeSessionId);
        AgentLog.Starting(logger, executable.Value, workingDirectory, resumeSessionId);
        try
        {
            var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Process.Start retornou nulo.");
            return Result<IClaudeProcess>.Success(new ClaudeProcess(process, options.ShutdownTimeout, logger));
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AgentLog.StartFailed(logger, exception.Message);
            return Error.Unavailable($"Não foi possível iniciar o Claude Code: {exception.Message}", ClaudeCodes.StartFailed);
        }
    }
}

internal sealed class ClaudeProcess : IClaudeProcess
{
    private const int StandardErrorLines = 8;

    private readonly Process _process;
    private readonly TimeSpan _shutdownTimeout;
    private readonly Queue<string> _standardError = new();
    private readonly Task _standardErrorPump;

    public ClaudeProcess(Process process, TimeSpan shutdownTimeout, ILogger logger)
    {
        (_process, _shutdownTimeout) = (process, shutdownTimeout);
        _standardErrorPump = PumpStandardErrorAsync(logger);
    }

    public Stream Input => _process.StandardInput.BaseStream;
    public Stream Output => _process.StandardOutput.BaseStream;

    /// <summary>
    /// SIGINT é a forma documentada de encerrar o turno guardando a conversa. O Windows não tem
    /// equivalente para processo sem console: encerra, e a conversa volta com <c>--resume</c>.
    /// </summary>
    public void Interrupt()
    {
        if (OperatingSystem.IsWindows())
            Kill();
        else if (!_process.HasExited)
            _process.SafeHandle.Signal(PosixSignal.SIGINT);
    }

    public async Task<(int? ExitCode, string? Detail)> WaitForExitAsync()
    {
        await _process.WaitForExitAsync().ConfigureAwait(false);
        await _standardErrorPump.ConfigureAwait(false);
        return (_process.ExitCode, _standardError.Count == 0 ? null : string.Join('\n', _standardError));
    }

    private async Task PumpStandardErrorAsync(ILogger logger)
    {
        try
        {
            while (await _process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                AgentLog.StandardError(logger, line);
                _standardError.Enqueue(line);
                if (_standardError.Count > StandardErrorLines)
                    _standardError.Dequeue();
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
        }
    }

    private void Kill()
    {
        try
        {
            if (!_process.HasExited)
                _process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }
    }

    /// <summary>Fechar o stdin encerra a conversa normalmente; depois do prazo, o processo é morto.</summary>
    public async ValueTask DisposeAsync()
    {
        using var timeout = new CancellationTokenSource(_shutdownTimeout);
        try
        {
            _process.StandardInput.Close();
            await _process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or InvalidOperationException)
        {
        }

        Kill();
        _process.Dispose();
    }
}