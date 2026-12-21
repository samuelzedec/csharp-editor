using System.Diagnostics;
using System.Globalization;
using System.Threading.Channels;

namespace Csharp.Editor.App.Infrastructure.Metrics;

/// <summary>
/// Marcadores de tempo da Fase 0 em <c>logs/metrics.log</c> (uma linha por medida:
/// <c>data nome valor unidade</c>). Gravação numa tarefa de fundo, nunca na UI thread.
/// Latência de tecla é amostrada e resumida em p50/p95 a cada 200 amostras e no desligamento.
/// </summary>
internal sealed class MetricsLog : IAsyncDisposable
{
    private const int SummaryEvery = 200;

    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Lock _gate = new();
    private readonly List<double> _keystrokes = [];
    private readonly HashSet<string> _once = [];
    private readonly Task _writer;
    private int _keystrokeTotal;

    /// <summary>Instante do início do processo, gravado no <c>Main</c>.</summary>
    public static long ProcessStart { get; set; } = Stopwatch.GetTimestamp();

    public MetricsLog(AppPaths paths)
    {
        FilePath = Path.Combine(paths.LogsDirectory, "metrics.log");
        _writer = Task.Run(WriteAsync);
    }

    public string FilePath { get; }

    public void RecordElapsed(string name, long startTimestamp) =>
        Write(name, Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture), "ms");

    public void Record(string name, double value, string unit) =>
        Write(name, value.ToString("F1", CultureInfo.InvariantCulture), unit);

    /// <summary>Grava só a primeira ocorrência da medida (ex.: primeiro diagnostic depois de abrir).</summary>
    public void RecordElapsedOnce(string key, string name, long startTimestamp)
    {
        lock (_gate)
        {
            if (!_once.Add(key))
                return;
        }

        RecordElapsed(name, startTimestamp);
    }

    public void RecordWorkingSet(string name)
    {
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        Record(name, process.WorkingSet64 / 1024d / 1024d, "MB");
    }

    public void AddKeystroke(double milliseconds)
    {
        List<double>? batch = null;
        lock (_gate)
        {
            _keystrokes.Add(milliseconds);
            _keystrokeTotal++;
            if (_keystrokes.Count >= SummaryEvery)
            {
                batch = [.. _keystrokes];
                _keystrokes.Clear();
            }
        }

        if (batch is not null)
            WriteKeystrokeSummary(batch);
    }

    public static (double P50, double P95) Percentiles(IReadOnlyList<double> samples)
    {
        if (samples.Count == 0)
            return (0, 0);

        var sorted = samples.Order().ToArray();
        return (At(0.50), At(0.95));

        double At(double percentile) => sorted[Math.Clamp((int)Math.Ceiling(percentile * sorted.Length) - 1, 0, sorted.Length - 1)];
    }

    public async ValueTask DisposeAsync()
    {
        List<double> remaining;
        lock (_gate)
            remaining = [.. _keystrokes];

        if (remaining.Count > 0)
            WriteKeystrokeSummary(remaining);

        RecordWorkingSet("memory.working_set_exit");
        _lines.Writer.TryComplete();
        await _writer;
    }

    private void WriteKeystrokeSummary(List<double> samples)
    {
        var (p50, p95) = Percentiles(samples);
        Write("editor.keystroke_to_frame", $"p50={p50.ToString("F1", CultureInfo.InvariantCulture)} p95={p95.ToString("F1", CultureInfo.InvariantCulture)} n={samples.Count}", "ms");
    }

    private void Write(string name, string value, string unit) =>
        _lines.Writer.TryWrite($"{DateTimeOffset.Now:yyyy-MM-ddTHH:mm:ss.fffzzz} {name} {value} {unit}".TrimEnd());

    /// <summary>
    /// <c>RuntimeFeature.IsDynamicCodeSupported</c> não serve: com <c>PublishAot</c> no projeto o build JIT
    /// também desliga o switch. No publish NativeAOT não existe o <c>.dll</c> gerenciado ao lado do executável.
    /// </summary>
    private static string RuntimeKind() =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, typeof(MetricsLog).Assembly.GetName().Name + ".dll")) ? "jit" : "aot";

    private async Task WriteAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        await File.AppendAllTextAsync(FilePath, $"{DateTimeOffset.Now:yyyy-MM-ddTHH:mm:ss.fffzzz} runtime {RuntimeKind()}{Environment.NewLine}");
        await foreach (var line in _lines.Reader.ReadAllAsync())
        {
            try
            {
                await File.AppendAllTextAsync(FilePath, line + Environment.NewLine);
            }
            catch (IOException)
            {
            }
        }
    }
}