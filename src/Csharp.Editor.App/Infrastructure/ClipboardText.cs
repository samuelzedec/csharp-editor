using Avalonia.Controls;
using Avalonia.Input.Platform;

namespace Csharp.Editor.App.Infrastructure;

/// <summary>Texto da área de transferência do sistema (o terminal usa direto; o editor usa o do AvaloniaEdit).</summary>
internal interface IClipboardText
{
    Task SetTextAsync(string text);

    Task<string?> GetTextAsync();
}

internal sealed class AvaloniaClipboardText : IClipboardText
{
    public TopLevel? Owner { get; set; }

    public async Task SetTextAsync(string text)
    {
        if (Owner?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(text);
    }

    public async Task<string?> GetTextAsync() =>
        Owner?.Clipboard is { } clipboard ? await clipboard.TryGetTextAsync() : null;
}