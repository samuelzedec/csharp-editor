using System.Globalization;

using Csharp.Editor.Core.Testing;

namespace Csharp.Editor.App.Features.Tests;

/// <summary>Contagem dos testes abaixo de um nó da árvore, por estado, e a duração somada.</summary>
internal readonly record struct TestTally(int Total, int Passed, int Failed, int Skipped, int Running, int Cancelled, TimeSpan? Duration)
{
    public int NotRun => Total - Passed - Failed - Skipped - Running - Cancelled;

    /// <summary>Estado do nó: o mais importante entre os dos testes (falhou &gt; rodando &gt; cancelado &gt; não rodou &gt; ignorado &gt; passou).</summary>
    public TestOutcome Outcome => this switch
    {
        { Failed: > 0 } => TestOutcome.Failed,
        { Running: > 0 } => TestOutcome.Running,
        { Cancelled: > 0 } => TestOutcome.Cancelled,
        { NotRun: > 0 } or { Total: 0 } => TestOutcome.NotRun,
        { Skipped: > 0 } => TestOutcome.Skipped,
        _ => TestOutcome.Passed,
    };

    public static TestTally Of(TestOutcome outcome, TimeSpan? duration) => new(
        1,
        outcome == TestOutcome.Passed ? 1 : 0,
        outcome == TestOutcome.Failed ? 1 : 0,
        outcome == TestOutcome.Skipped ? 1 : 0,
        outcome == TestOutcome.Running ? 1 : 0,
        outcome == TestOutcome.Cancelled ? 1 : 0,
        duration);

    public static TestTally operator +(TestTally left, TestTally right) => new(
        left.Total + right.Total,
        left.Passed + right.Passed,
        left.Failed + right.Failed,
        left.Skipped + right.Skipped,
        left.Running + right.Running,
        left.Cancelled + right.Cancelled,
        (left.Duration, right.Duration) switch
        {
            (null, null) => null,
            var (a, b) => (a ?? TimeSpan.Zero) + (b ?? TimeSpan.Zero),
        });

    /// <summary>Resumo em pt-br, só com o que não é zero (ex.: <c>28 testes · 20 passaram · 4 falharam</c>).</summary>
    public string Summary()
    {
        if (Total == 0)
            return "Nenhum teste";

        List<string> parts = [Total == 1 ? "1 teste" : $"{Total} testes"];
        Add(Passed, "passou", "passaram");
        Add(Failed, "falhou", "falharam");
        Add(Skipped, "ignorado", "ignorados");
        Add(Running, "rodando", "rodando");
        Add(Cancelled, "cancelado", "cancelados");
        Add(NotRun, "não executado", "não executados");
        return string.Join(" · ", parts);

        void Add(int count, string one, string many)
        {
            if (count > 0)
                parts.Add($"{count} {(count == 1 ? one : many)}");
        }
    }

    /// <summary>Duração curta em pt-br: <c>12 ms</c>, <c>1,4 s</c>, <c>2 min 5 s</c>.</summary>
    public static string FormatDuration(TimeSpan duration) => duration.TotalMilliseconds switch
    {
        < 1000 => $"{Math.Round(duration.TotalMilliseconds).ToString(CultureInfo.InvariantCulture)} ms",
        < 60_000 => $"{duration.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ',')} s",
        _ => $"{(int)duration.TotalMinutes} min {duration.Seconds} s",
    };
}