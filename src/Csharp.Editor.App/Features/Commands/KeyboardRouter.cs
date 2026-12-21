using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.App.Features.Commands;

/// <summary>
/// Único ponto da IDE que olha para teclas de atalho: intercepta o KeyDown na janela (fase túnel),
/// resolve pelo <see cref="Keymap"/> no contexto do controle focado e executa pelo
/// <see cref="CommandRegistry"/>. Nenhum controle trata atalho no próprio KeyDown (ADR-0009).
/// </summary>
internal sealed partial class KeyboardRouter(CommandRegistry registry, KeymapProvider keymaps, ILogger<KeyboardRouter> logger)
{
    public void Attach(TopLevel topLevel) =>
        topLevel.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (keymaps.Current is not { } keymap)
            return;

        var context = e.Source is Control control ? CommandScope.GetContext(control) : null;
        var resolution = keymap.Resolve(new KeyStroke(e.Key, e.KeyModifiers), context, id => registry.CanExecute(id));
        if (resolution.IsPending)
        {
            e.Handled = true;
            return;
        }

        if (resolution.CommandId is { } commandId)
        {
            e.Handled = true;
            LogShortcut(logger, commandId, context);
            _ = registry.ExecuteAsync(commandId);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Atalho executou {CommandId} no contexto {Context}")]
    private static partial void LogShortcut(ILogger logger, string commandId, string? context);
}