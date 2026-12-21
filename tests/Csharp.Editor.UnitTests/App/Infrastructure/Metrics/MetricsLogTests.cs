using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Metrics;

namespace Csharp.Editor.UnitTests.App.Infrastructure.Metrics;

public sealed class MetricsLogTests : IDisposable
{
    private readonly string _logs = Path.Combine(Path.GetTempPath(), $"metrics-{Guid.NewGuid():N}");

    [Fact(DisplayName = "Deve calcular p50 e p95 pelo método do posto mais próximo")]
    [Trait("Category", "Success")]
    public void Percentiles_Samples_ShouldUseNearestRank()
    {
        // Arrange
        double[] samples = [.. Enumerable.Range(1, 100).Select(value => (double)value).Reverse()];

        // Act
        var (p50, p95) = MetricsLog.Percentiles(samples);

        // Assert
        p50.ShouldBe(50);
        p95.ShouldBe(95);
        MetricsLog.Percentiles([]).ShouldBe((0, 0));
    }

    [Fact(DisplayName = "Deve gravar as medidas em metrics.log, a primeira ocorrência só uma vez e o resumo de teclas ao fechar")]
    [Trait("Category", "Success")]
    public async Task DisposeAsync_AfterRecords_ShouldWriteLines()
    {
        // Arrange
        var metrics = new MetricsLog(new AppPaths { LogsDirectory = _logs });
        var start = System.Diagnostics.Stopwatch.GetTimestamp();

        // Act
        metrics.RecordElapsedOnce("a", "solution.first_diagnostic_shown", start);
        metrics.RecordElapsedOnce("a", "solution.first_diagnostic_shown", start);
        metrics.AddKeystroke(4);
        metrics.AddKeystroke(8);
        await metrics.DisposeAsync();
        var lines = await File.ReadAllLinesAsync(metrics.FilePath, TestContext.Current.CancellationToken);

        // Assert
        lines.Count(line => line.Contains("solution.first_diagnostic_shown", StringComparison.Ordinal)).ShouldBe(1);
        lines.ShouldContain(line => line.Contains("editor.keystroke_to_frame p50=4.0 p95=8.0 n=2 ms", StringComparison.Ordinal));
        lines.ShouldContain(line => line.Contains("runtime jit", StringComparison.Ordinal));
        lines.ShouldContain(line => line.Contains("memory.working_set_exit", StringComparison.Ordinal));
    }

    public void Dispose()
    {
        if (Directory.Exists(_logs))
            Directory.Delete(_logs, recursive: true);
    }
}