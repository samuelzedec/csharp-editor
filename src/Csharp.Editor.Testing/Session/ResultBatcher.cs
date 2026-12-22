using Csharp.Editor.Core.Testing;

namespace Csharp.Editor.Testing.Session;

/// <summary>
/// Junta os resultados que chegam dos runners e entrega em lote a cada <c>interval</c>, só o último
/// de cada teste, para a UI redesenhar poucas vezes numa execução grande.
/// </summary>
internal sealed class ResultBatcher : IDisposable
{
    private readonly Lock _lock = new();
    private readonly Lock _deliverLock = new();
    private readonly Action<IReadOnlyList<TestCaseResult>> _deliver;
    private readonly ITimer _timer;
    private readonly TimeSpan _interval;
    private Dictionary<string, TestCaseResult> _pending = new(StringComparer.Ordinal);
    private bool _scheduled;

    public ResultBatcher(TimeSpan interval, Action<IReadOnlyList<TestCaseResult>> deliver, TimeProvider timeProvider)
    {
        _interval = interval;
        _deliver = deliver;
        _timer = timeProvider.CreateTimer(_ => Flush(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public void Add(TestCaseResult result)
    {
        lock (_lock)
        {
            _pending[result.TestId] = result;
            if (_scheduled)
                return;

            _scheduled = true;
        }

        _timer.Change(_interval, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Entrega agora o que estiver pendente.</summary>
    public void Flush()
    {
        // Entrega fora do lock, mas um lote por vez, para dois lotes nunca chegarem invertidos.
        lock (_deliverLock)
        {
            Dictionary<string, TestCaseResult> batch;
            lock (_lock)
            {
                _scheduled = false;
                if (_pending.Count == 0)
                    return;

                batch = _pending;
                _pending = new(StringComparer.Ordinal);
            }

            // O timer não é desarmado: se disparar depois, não acha nada pendente ou adianta um lote.
            _deliver([.. batch.Values]);
        }
    }

    public void Dispose() => _timer.Dispose();
}