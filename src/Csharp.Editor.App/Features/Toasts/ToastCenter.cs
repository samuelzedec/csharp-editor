using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Csharp.Editor.App.Infrastructure;

namespace Csharp.Editor.App.Features.Toasts;

internal enum ToastKind
{
    Info,
    Warning,
    Error,
}

/// <summary>Um aviso flutuante. Com o ponteiro em cima (<see cref="IsHeld"/>) ele não some.</summary>
internal sealed partial class Toast(ToastKind kind, string title, string? message, Action<Toast> dismiss) : ObservableObject
{
    public ToastKind Kind { get; } = kind;

    public string Title { get; } = title;

    public string? Message { get; } = message;

    public bool IsError => Kind == ToastKind.Error;

    public bool IsWarning => Kind == ToastKind.Warning;

    public bool IsHeld { get; set; }

    internal ITimer? Timer { get; set; }

    [RelayCommand]
    private void Dismiss() => dismiss(this);
}

/// <summary>
/// Avisos flutuantes da janela: aparecem no canto da área do editor e somem sozinhos. Um aviso com o mesmo título
/// substitui o anterior, para tentativas repetidas não empilharem.
/// </summary>
internal sealed class ToastCenter(IUiDispatcher? ui = null, TimeProvider? time = null)
{
    public const int MaxVisible = 4;

    public static readonly TimeSpan NoticeDuration = TimeSpan.FromSeconds(6);

    public static readonly TimeSpan ErrorDuration = TimeSpan.FromSeconds(12);

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public ObservableCollection<Toast> Items { get; } = [];

    public void Info(string title, string? message = null) => Show(ToastKind.Info, title, message);

    public void Warning(string title, string? message = null) => Show(ToastKind.Warning, title, message);

    public void Error(string title, string? message = null) => Show(ToastKind.Error, title, message);

    /// <summary>Tira o aviso com este título, quando o problema dele se resolveu.</summary>
    public void Dismiss(string title)
    {
        if (Items.FirstOrDefault(toast => toast.Title == title) is { } toast)
            Remove(toast);
    }

    private void Show(ToastKind kind, string title, string? message)
    {
        Dismiss(title);
        while (Items.Count >= MaxVisible)
            Remove(Items[0]);

        var toast = new Toast(kind, title, message, Remove);
        Items.Add(toast);
        toast.Timer = _time.CreateTimer(_ => Post(() => Expire(toast)), null, DurationOf(kind), Timeout.InfiniteTimeSpan);
    }

    private static TimeSpan DurationOf(ToastKind kind) => kind == ToastKind.Error ? ErrorDuration : NoticeDuration;

    private void Expire(Toast toast)
    {
        if (toast.IsHeld)
            toast.Timer?.Change(NoticeDuration, Timeout.InfiniteTimeSpan);
        else
            Remove(toast);
    }

    private void Remove(Toast toast)
    {
        toast.Timer?.Dispose();
        toast.Timer = null;
        Items.Remove(toast);
    }

    private void Post(Action action)
    {
        if (ui is null)
            action();
        else
            ui.Post(action);
    }
}