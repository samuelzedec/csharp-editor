using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Testing;
using Csharp.Editor.Protocol.JsonRpc;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.Testing.Mtp;

/// <summary>
/// Um processo de teste em modo servidor do MTP (<c>--server jsonrpc</c>) e a conexão JSON-RPC com
/// ele. Nós escutamos em loopback e o processo conecta. O servidor atual não aceita mais de um pedido
/// por processo, então cada descoberta ou execução abre uma sessão nova.
/// </summary>
internal sealed partial class MtpSession : IAsyncDisposable
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan UpdatesTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(2);

    private readonly Process _process;
    private readonly TcpClient _client;
    private readonly JsonRpcConnection _connection;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, Run> _runs = new(StringComparer.Ordinal);

    private MtpSession(Process process, TcpClient client, ILogger logger)
    {
        _process = process;
        _client = client;
        _logger = logger;
        var stream = client.GetStream();
        _connection = JsonRpcConnection.FromStreams(stream, stream, logger);
        _connection.AddNotificationHandler(MtpMethods.TestUpdates, MtpJsonContext.Default.MtpTestUpdatesParams, (parameters, _) =>
        {
            if (parameters?.RunId is { } runId && _runs.TryGetValue(runId, out var run))
                run.Apply(parameters.Changes);

            return ValueTask.CompletedTask;
        });
        _connection.AddNotificationHandler(MtpMethods.Log, MtpJsonContext.Default.MtpLogParams, (parameters, _) =>
        {
            if (parameters?.Message is { } message)
                LogServer(_logger, parameters.Level ?? "?", message);

            return ValueTask.CompletedTask;
        });
        _connection.AddNotificationHandler(MtpMethods.Telemetry, (_, _) => ValueTask.CompletedTask);
        _connection.Start();
    }

    /// <summary>Inicia o processo de teste, espera a conexão e faz o <c>initialize</c>.</summary>
    public static async Task<Result<MtpSession>> StartAsync(TestProject project, ILogger logger, CancellationToken cancellationToken)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var info = new ProcessStartInfo("dotnet", ["exec", project.TargetPath, "--server", "jsonrpc", "--client-host", "127.0.0.1", "--client-port", port.ToString(CultureInfo.InvariantCulture)])
        {
            WorkingDirectory = Path.GetDirectoryName(project.TargetPath)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        var process = Process.Start(info);
        if (process is null)
            return Error.Unavailable($"Não foi possível iniciar os testes de {project.Name}.", TestingCodes.ProcessFailed);

        _ = DrainAsync(process.StandardOutput, logger, project.Name);
        _ = DrainAsync(process.StandardError, logger, project.Name);

        TcpClient client;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ConnectTimeout);
            var accept = listener.AcceptTcpClientAsync(timeout.Token).AsTask();
            var exited = process.WaitForExitAsync(timeout.Token);
            if (await Task.WhenAny(accept, exited).ConfigureAwait(false) != accept)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Kill(process);
                process.Dispose();
                return Error.Unavailable($"Os testes de {project.Name} não conectaram no modo servidor do MTP.", TestingCodes.ProcessFailed);
            }

            client = await accept.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            process.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
            return Error.Unavailable($"Os testes de {project.Name} não conectaram a tempo no modo servidor do MTP.", TestingCodes.ProcessFailed);
        }

        var session = new MtpSession(process, client, logger);
        var initialize = await session._connection.SendRequestAsync(
            MtpMethods.Initialize,
            new MtpInitializeParams { ProcessId = Environment.ProcessId, ClientInfo = new MtpClientInfo { Name = "Csharp.Editor", Version = "1.0" } },
            MtpJsonContext.Default.MtpInitializeParams,
            MtpJsonContext.Default.JsonElement,
            cancellationToken).ConfigureAwait(false);
        if (initialize.IsFailure)
        {
            await session.DisposeAsync().ConfigureAwait(false);
            return Error.Protocol($"O initialize do MTP falhou em {project.Name}: {initialize.Error.Message}", TestingCodes.ProtocolFailed);
        }

        return session;
    }

    /// <summary>
    /// Envia uma descoberta ou execução e entrega cada nó recebido a <paramref name="onNode"/>, até a
    /// resposta e o aviso de fim das atualizações.
    /// </summary>
    public async Task<Result> RequestAsync(string method, IReadOnlyList<MtpNodeReference>? tests, Action<JsonElement> onNode, CancellationToken cancellationToken)
    {
        var runId = Guid.NewGuid().ToString();
        var run = new Run(onNode);
        _runs[runId] = run;
        try
        {
            var response = await _connection.SendRequestAsync(
                method,
                new MtpRunParams { RunId = runId, Tests = tests },
                MtpJsonContext.Default.MtpRunParams,
                MtpJsonContext.Default.JsonElement,
                cancellationToken).ConfigureAwait(false);
            if (response.IsFailure)
                return Error.Protocol($"{method} falhou: {response.Error.Message}", TestingCodes.ProtocolFailed);

            // A resposta pode passar na frente das últimas notificações, que têm fila própria.
            try
            {
                await run.Completed.WaitAsync(UpdatesTimeout, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                LogUpdatesTimeout(_logger, method);
            }

            return Result.Success();
        }
        finally
        {
            _runs.TryRemove(runId, out _);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!_process.HasExited)
            {
                using var timeout = new CancellationTokenSource(ExitTimeout);
                await _connection.SendNotificationAsync(MtpMethods.Exit, new MtpEmpty(), MtpJsonContext.Default.MtpEmpty, timeout.Token).ConfigureAwait(false);
                await _process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException or InvalidOperationException)
        {
        }

        Kill(_process);
        await _connection.DisposeAsync().ConfigureAwait(false);
        _client.Dispose();
        _process.Dispose();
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

    private static async Task DrainAsync(StreamReader reader, ILogger logger, string project)
    {
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
                LogProcessOutput(logger, project, line);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
        }
    }

    private sealed class Run(Action<JsonElement> onNode)
    {
        private readonly TaskCompletionSource _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Completed => _completed.Task;

        public void Apply(IReadOnlyList<MtpNodeChange>? changes)
        {
            if (changes is null)
            {
                _completed.TrySetResult();
                return;
            }

            foreach (var change in changes)
            {
                if (change.Node.ValueKind == JsonValueKind.Object)
                    onNode(change.Node);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "MTP {Level}: {Message}")]
    private static partial void LogServer(ILogger logger, string level, string message);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Saída do processo de teste {Project}: {Line}")]
    private static partial void LogProcessOutput(ILogger logger, string project, string line);

    [LoggerMessage(Level = LogLevel.Warning, Message = "O MTP respondeu {Method} sem avisar o fim das atualizações a tempo")]
    private static partial void LogUpdatesTimeout(ILogger logger, string method);
}