using System.Collections.Concurrent;

using Csharp.Editor.App.Infrastructure;

namespace Csharp.Editor.UnitTests.Fakers;

/// <summary>
/// "UI thread" de teste: uma thread só, com <see cref="SynchronizationContext"/> próprio. Objetos com
/// afinidade de thread (o <c>TextDocument</c> do AvaloniaEdit) precisam ser criados e usados nela.
/// </summary>
internal sealed class SingleThreadDispatcher : IUiDispatcher, IDisposable
{
    private readonly BlockingCollection<Action> _queue = [];
    private readonly Thread _thread;

    public SingleThreadDispatcher()
    {
        _thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new Context(this));
            foreach (var action in _queue.GetConsumingEnumerable())
                action();
        })
        { IsBackground = true, Name = "ui-de-teste" };
        _thread.Start();
    }

    /// <summary>Depois do <see cref="Dispose"/>, descarta (continuações atrasadas de trabalho já cancelado).</summary>
    public void Post(Action action)
    {
        try
        {
            _queue.Add(action);
        }
        catch (InvalidOperationException) when (_queue.IsAddingCompleted)
        {
        }
    }

    /// <summary>Roda o corpo do teste na thread; os awaits voltam para ela.</summary>
    public Task RunAsync(Func<Task> body)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(async () =>
        {
            try
            {
                await body();
                completion.SetResult();
            }
            catch (Exception exception)
            {
                completion.SetException(exception);
            }
        });
        return completion.Task;
    }

    public void Dispose() => _queue.CompleteAdding();

    private sealed class Context(SingleThreadDispatcher owner) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => owner.Post(() => d(state));
    }
}