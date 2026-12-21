using System.Globalization;
using System.Text;
using System.Threading.Channels;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.App.Infrastructure.Logging;

/// <summary>
/// Logger mínimo em arquivo (<c>logs/app.log</c>), gravado em background para não bloquear a UI thread.
/// </summary>
internal sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task _writer;
    private readonly LogLevel _minimumLevel;

    public FileLoggerProvider(string filePath, LogLevel minimumLevel)
    {
        _minimumLevel = minimumLevel;
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        _writer = Task.Run(() => WriteLoopAsync(filePath));
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    private async Task WriteLoopAsync(string filePath)
    {
        await using var stream = new FileStream(filePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 4096, useAsync: true);
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        while (await _lines.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            while (_lines.Reader.TryRead(out var line))
                await writer.WriteLineAsync(line).ConfigureAwait(false);

            await writer.FlushAsync().ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        _lines.Writer.TryComplete();
        _writer.Wait(TimeSpan.FromSeconds(2));
    }

    private sealed class FileLogger(FileLoggerProvider provider, string category) : ILogger
    {
        private readonly string _shortCategory = category[(category.LastIndexOf('.') + 1)..];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= provider._minimumLevel && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;

            var time = DateTimeOffset.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
            var line = $"[{time}] {logLevel,-11} {_shortCategory}: {formatter(state, exception)}";
            provider._lines.Writer.TryWrite(exception is null ? line : $"{line}\n{exception}");
        }
    }
}