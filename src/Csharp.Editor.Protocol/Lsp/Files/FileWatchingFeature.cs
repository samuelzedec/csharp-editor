using System.Text.Json;
using System.Threading.Channels;

using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.JsonRpc;
using Csharp.Editor.Protocol.Lsp.Client;
using Csharp.Editor.Protocol.Lsp.Messages;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.Protocol.Lsp.Files;

/// <summary>
/// Watcher de arquivos do cliente (<c>workspace/didChangeWatchedFiles</c>). O Roslyn registra padrões
/// relativos a pastas (<c>{ baseUri, pattern }</c>) e troca os registros com frequência; cada pasta base
/// tem um único <see cref="FileSystemWatcher"/>, compartilhado entre os registros. As mudanças vão em
/// lote (<see cref="BatchDelay"/>), sem repetir o mesmo arquivo. Com isso o servidor desliga o watcher dele.
/// </summary>
public sealed partial class FileWatchingFeature(ILogger<FileWatchingFeature>? logger = null) : ILanguageServerFeature, ICapabilityRegistrationHandler, IAsyncDisposable
{
    public const string Method = "workspace/didChangeWatchedFiles";

    private const int Created = 1;
    private const int Changed = 2;
    private const int Deleted = 3;

    private readonly ILogger _logger = logger ?? NullLogger<FileWatchingFeature>.Instance;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, IReadOnlyList<Watch>> _registrations = [];
    private readonly Dictionary<(string Directory, bool Recursive), DirectoryWatcher> _watchers = [];
    private readonly Channel<FileEvent> _events = Channel.CreateUnbounded<FileEvent>(new UnboundedChannelOptions { SingleReader = true });
    private JsonRpcConnection? _connection;
    private Task? _pump;

    public TimeSpan BatchDelay { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>Pastas observadas agora (diagnóstico e testes).</summary>
    public IReadOnlyList<string> WatchedDirectories
    {
        get
        {
            lock (_gate)
                return [.. _watchers.Keys.Select(key => key.Directory)];
        }
    }

    public void Configure(JsonRpcConnection connection)
    {
    }

    public Task OnSessionReadyAsync(JsonRpcConnection connection, CancellationToken cancellationToken)
    {
        _connection = connection;
        _pump ??= Task.Run(PumpAsync, CancellationToken.None);
        return Task.CompletedTask;
    }

    public void OnSessionEnded()
    {
        _connection = null;
        lock (_gate)
        {
            _registrations.Clear();
            foreach (var watcher in _watchers.Values)
                watcher.Dispose();

            _watchers.Clear();
        }
    }

    public void OnRegistrations(RegistrationParams registrations)
    {
        foreach (var registration in registrations.Registrations)
        {
            if (registration.Method != Method || registration.RegisterOptions is not { ValueKind: JsonValueKind.Object } options
                || !options.TryGetProperty("watchers", out var watchers) || watchers.ValueKind != JsonValueKind.Array)
                continue;

            List<Watch> watches = [];
            foreach (var watcher in watchers.EnumerateArray())
            {
                if (ToWatch(watcher) is { } watch)
                    watches.Add(watch);
            }

            lock (_gate)
            {
                Remove(registration.Id);
                _registrations[registration.Id] = watches;
                foreach (var watch in watches)
                    Acquire(watch);
            }
        }
    }

    public void OnUnregistrations(UnregistrationParams unregistrations)
    {
        lock (_gate)
        {
            foreach (var unregistration in unregistrations.Unregisterations.Where(item => item.Method == Method))
                Remove(unregistration.Id);
        }
    }

    public async ValueTask DisposeAsync()
    {
        OnSessionEnded();
        _events.Writer.TryComplete();
        if (_pump is not null)
            await _pump.ConfigureAwait(false);
    }

    private static Watch? ToWatch(JsonElement watcher)
    {
        if (!watcher.TryGetProperty("globPattern", out var glob))
            return null;

        var kind = watcher.TryGetProperty("kind", out var kindElement) && kindElement.ValueKind == JsonValueKind.Number ? kindElement.GetInt32() : 7;
        string? baseUri = null;
        string? pattern = null;
        if (glob.ValueKind == JsonValueKind.Object)
        {
            pattern = glob.TryGetProperty("pattern", out var patternElement) ? patternElement.GetString() : null;
            if (glob.TryGetProperty("baseUri", out var baseElement))
            {
                baseUri = baseElement.ValueKind switch
                {
                    JsonValueKind.String => baseElement.GetString(),
                    JsonValueKind.Object when baseElement.TryGetProperty("uri", out var folder) => folder.GetString(),
                    _ => null,
                };
            }
        }

        // Padrão solto (sem baseUri) não aparece no Roslyn; sem pasta base não há o que observar.
        if (pattern is null || baseUri is null || DocumentUri.Parse(baseUri) is not { IsSuccess: true } uri || uri.Value!.ToFilePath() is not { IsSuccess: true } directory)
            return null;

        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory.Value!));
        return new Watch(path, new GlobPattern(pattern), kind);
    }

    private void Remove(string id)
    {
        if (!_registrations.Remove(id, out var watches))
            return;

        foreach (var watch in watches)
        {
            var key = (watch.Directory, watch.Pattern.IsRecursive);
            if (_watchers.TryGetValue(key, out var watcher) && watcher.Release(watch))
            {
                watcher.Dispose();
                _watchers.Remove(key);
            }
        }
    }

    private void Acquire(Watch watch)
    {
        var key = (watch.Directory, watch.Pattern.IsRecursive);
        if (!_watchers.TryGetValue(key, out var watcher))
        {
            if (!Directory.Exists(watch.Directory))
                return;

            try
            {
                watcher = new DirectoryWatcher(watch.Directory, watch.Pattern.IsRecursive, OnFileSystemEvent, exception => LogWatcherError(_logger, watch.Directory, exception));
            }
            catch (Exception exception) when (exception is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                LogWatcherError(_logger, watch.Directory, exception);
                return;
            }

            _watchers[key] = watcher;
        }

        watcher.Add(watch);
    }

    private void OnFileSystemEvent(DirectoryWatcher watcher, string fullPath, int type)
    {
        var relative = Path.GetRelativePath(watcher.Directory, fullPath).Replace('\\', '/');
        var flag = type switch
        {
            Created => 1,
            Changed => 2,
            _ => 4,
        };

        if (watcher.Matches(relative, flag))
            _events.Writer.TryWrite(new FileEvent { Uri = DocumentUri.FromFilePath(fullPath).Value, Type = type });
    }

    /// <summary>Junta as mudanças por <see cref="BatchDelay"/>; o mesmo arquivo vai uma vez, com o último tipo.</summary>
    private async Task PumpAsync()
    {
        var reader = _events.Reader;
        while (await reader.WaitToReadAsync().ConfigureAwait(false))
        {
            await Task.Delay(BatchDelay).ConfigureAwait(false);
            var batch = new Dictionary<string, FileEvent>(StringComparer.Ordinal);
            while (reader.TryRead(out var change))
            {
                batch[change.Uri] = batch.TryGetValue(change.Uri, out var previous) ? Merge(previous, change) : change;
            }

            if (_connection is not { } connection || batch.Count == 0)
                continue;

            try
            {
                await connection.SendNotificationAsync(Method, new DidChangeWatchedFilesParams { Changes = [.. batch.Values] }, LspJsonContext.Default.DidChangeWatchedFilesParams, CancellationToken.None).ConfigureAwait(false);
                LogBatchSent(_logger, batch.Count);
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
            {
                LogSendFailed(_logger, exception);
            }
        }
    }

    /// <summary>Criado e depois alterado continua "criado"; criado e apagado no mesmo lote vira "apagado".</summary>
    private static FileEvent Merge(FileEvent previous, FileEvent next) =>
        previous.Type == Created && next.Type == Changed ? previous : next;

    private sealed record Watch(string Directory, GlobPattern Pattern, int Kind);

    private sealed class DirectoryWatcher : IDisposable
    {
        private readonly FileSystemWatcher _watcher;
        private readonly List<Watch> _watches = [];

        public DirectoryWatcher(string directory, bool recursive, Action<DirectoryWatcher, string, int> onEvent, Action<Exception> onError)
        {
            Directory = directory;
            _watcher = new FileSystemWatcher(directory)
            {
                IncludeSubdirectories = recursive,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                InternalBufferSize = 64 * 1024,
            };
            _watcher.Created += (_, e) => onEvent(this, e.FullPath, Created);
            _watcher.Changed += (_, e) => onEvent(this, e.FullPath, Changed);
            _watcher.Deleted += (_, e) => onEvent(this, e.FullPath, Deleted);
            _watcher.Renamed += (_, e) =>
            {
                onEvent(this, e.OldFullPath, Deleted);
                onEvent(this, e.FullPath, Created);
            };
            _watcher.Error += (_, e) => onError(e.GetException());
            _watcher.EnableRaisingEvents = true;
        }

        public string Directory { get; }

        public void Add(Watch watch)
        {
            lock (_watches)
                _watches.Add(watch);
        }

        /// <returns>Se não sobrou nenhum registro usando esta pasta.</returns>
        public bool Release(Watch watch)
        {
            lock (_watches)
            {
                _watches.Remove(watch);
                return _watches.Count == 0;
            }
        }

        public bool Matches(string relative, int flag)
        {
            lock (_watches)
                return _watches.Any(watch => (watch.Kind & flag) != 0 && watch.Pattern.IsMatch(relative));
        }

        public void Dispose() => _watcher.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falha no watcher de {Directory}")]
    private static partial void LogWatcherError(ILogger logger, string directory, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Enviadas {Count} mudanças de arquivo ao servidor")]
    private static partial void LogBatchSent(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Não foi possível enviar mudanças de arquivo ao servidor")]
    private static partial void LogSendFailed(ILogger logger, Exception exception);
}