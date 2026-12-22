using Microsoft.Extensions.Logging;

namespace Csharp.Editor.Data.Server;

/// <summary>Log em uma linha por mensagem na saída de erro; a saída padrão é do protocolo.</summary>
internal sealed class StandardErrorLoggerProvider : ILoggerProvider
{
    private static readonly Lock Gate = new();

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var line = $"[{logLevel}] {category}: {formatter(state, exception)}".ReplaceLineEndings(" ");
            if (exception is not null)
                line += $" | {exception.GetType().Name}: {exception.Message}".ReplaceLineEndings(" ");

            lock (Gate)
                Console.Error.WriteLine(line);
        }
    }
}