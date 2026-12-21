using Avalonia.Threading;

namespace Csharp.Editor.App.Infrastructure;

/// <summary>
/// Entrada única para levar trabalho de threads de background para a UI thread. Sempre assíncrono
/// (<c>Post</c>), nunca <c>Invoke</c> síncrono.
/// </summary>
internal interface IUiDispatcher
{
    void Post(Action action);
}

internal sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    public void Post(Action action) => Dispatcher.UIThread.Post(action);
}
