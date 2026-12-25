using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Protocol.Dotnet;
using Csharp.Editor.Testing.Cli;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.Testing.VSTest;

/// <summary>
/// Um <c>vstest.console</c> em modo de design (<c>--port</c>) e a conexão com ele. Nós escutamos em
/// loopback, ele conecta, e a versão do protocolo é negociada antes de qualquer pedido.
/// </summary>
internal sealed partial class VSTestSession : IAsyncDisposable
{
    /// <summary>Versão mais nova do protocolo que este cliente fala.</summary>
    public const int ClientProtocolVersion = 7;

    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(2);

    private readonly Process? _process;
    private readonly TcpClient? _client;
    private readonly Stream _stream;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private int _version = ClientProtocolVersion;

    internal VSTestSession(Stream stream, ILogger logger, Process? process = null, TcpClient? client = null)
    {
        _stream = stream;
        _logger = logger;
        _process = process;
        _client = client;
    }

    public int ProtocolVersion => _version;

    /// <summary>Inicia o <c>vstest.console</c>, espera a conexão e negocia a versão do protocolo.</summary>
    public static async Task<Result<VSTestSession>> StartAsync(string consolePath, string workingDirectory, ILogger logger, CancellationToken cancellationToken)
    {
        var launched = await LoopbackProcess.LaunchAsync(
            "o vstest.console",
            "dotnet",
            port => ["exec", consolePath, $"--port:{port.ToString(CultureInfo.InvariantCulture)}", $"--parentprocessid:{Environment.ProcessId.ToString(CultureInfo.InvariantCulture)}"],
            workingDirectory,
            logger,
            cancellationToken).ConfigureAwait(false);
        if (launched.IsFailure)
            return launched.Error;

        var (process, client) = launched.Value;
        var session = new VSTestSession(client.GetStream(), logger, process, client);
        var handshake = await session.HandshakeAsync(cancellationToken).ConfigureAwait(false);
        if (handshake.IsFailure)
        {
            await session.DisposeAsync().ConfigureAwait(false);
            return handshake.Error;
        }

        return session;
    }

    internal async Task<Result> HandshakeAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(HandshakeTimeout);
        try
        {
            if (await ReceiveAsync(timeout.Token).ConfigureAwait(false) is not { MessageType: VSTestMessageTypes.SessionConnected })
                return Error.Protocol("O vstest.console não confirmou a conexão.", TestingCodes.ProtocolFailed);

            await SendAsync(VSTestMessageTypes.ProtocolVersion, ClientProtocolVersion, VSTestJsonContext.Default.Int32, timeout.Token).ConfigureAwait(false);
            if (await ReceiveAsync(timeout.Token).ConfigureAwait(false) is not { MessageType: VSTestMessageTypes.ProtocolVersion, Payload.ValueKind: JsonValueKind.Number } reply)
                return Error.Protocol("O vstest.console não respondeu a versão do protocolo.", TestingCodes.ProtocolFailed);

            _version = Math.Min(ClientProtocolVersion, reply.Payload.GetInt32());
            return Result.Success();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Error.Protocol("O vstest.console não completou a negociação a tempo.", TestingCodes.ProtocolFailed);
        }
    }

    public Task SendAsync(string messageType, CancellationToken cancellationToken) =>
        SendAsync<object?>(messageType, null, null, cancellationToken);

    public async Task SendAsync<TPayload>(string messageType, TPayload payload, JsonTypeInfo<TPayload>? payloadType, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();

            // A primeira mensagem (a negociação) vai sem versão, como o cliente oficial faz.
            if (messageType != VSTestMessageTypes.ProtocolVersion)
                writer.WriteNumber("Version", _version);

            writer.WriteString("MessageType", messageType);
            if (payloadType is not null)
            {
                writer.WritePropertyName("Payload");
                JsonSerializer.Serialize(writer, payload, payloadType);
            }

            writer.WriteEndObject();
        }

        var json = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await VSTestFraming.WriteAsync(_stream, json, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>
    /// Próxima mensagem do <c>vstest.console</c>. As mensagens de log (<c>TestSession.Message</c>) vão
    /// direto para o log e não saem daqui. <see langword="null"/> quando a conexão fecha.
    /// </summary>
    public async Task<VSTestMessage?> ReceiveAsync(CancellationToken cancellationToken)
    {
        while (await VSTestFraming.ReadAsync(_stream, cancellationToken).ConfigureAwait(false) is { } text)
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            var type = root.TryGetProperty("MessageType", out var typeElement) ? typeElement.GetString() ?? string.Empty : string.Empty;
            var payload = root.TryGetProperty("Payload", out var payloadElement) ? payloadElement.Clone() : default;
            if (type != VSTestMessageTypes.SessionMessage)
                return new VSTestMessage(type, payload);

            if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("Message", out var message) && message.GetString() is { } line)
            {
                var level = payload.TryGetProperty("MessageLevel", out var levelElement) && levelElement.TryGetInt32(out var number) ? number : 0;
                LogConsoleMessage(_logger, level == 2 ? LogLevel.Warning : LogLevel.Debug, line);
            }
        }

        return null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_process is not null)
        {
            try
            {
                if (!_process.HasExited)
                {
                    using var timeout = new CancellationTokenSource(ExitTimeout);
                    await SendAsync(VSTestMessageTypes.SessionTerminate, timeout.Token).ConfigureAwait(false);
                    await _process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                }
            }
            catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException or InvalidOperationException)
            {
            }

            LoopbackProcess.Kill(_process);
            _process.Dispose();
        }

        _client?.Dispose();
        _writeLock.Dispose();
    }

    [LoggerMessage(Message = "vstest.console: {Message}")]
    private static partial void LogConsoleMessage(ILogger logger, LogLevel level, string message);
}