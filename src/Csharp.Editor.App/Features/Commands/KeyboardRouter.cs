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
    private readonly DoubleShiftDetector _doubleShift = new();

    public void Attach(TopLevel topLevel)
    {
        topLevel.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        topLevel.AddHandler(InputElement.KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        _doubleShift.Press(e.Key, e.KeyModifiers);
        if (KeyStroke.IsModifierKey(e.Key))
            return;

        Dispatch(new KeyStroke(e.Key, e.KeyModifiers), e);
    }

    /// <summary>No terminal o Shift é do programa: lá o Shift duplo não dispara nada.</summary>
    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (_doubleShift.Release(e.Key) && (e.Source is not Control control || CommandScope.GetContext(control) != CommandContexts.Terminal))
            Dispatch(KeyStroke.DoubleShift, e);
    }

    private void Dispatch(KeyStroke stroke, KeyEventArgs e)
    {
        if (keymaps.Current is not { } keymap)
            return;

        var context = e.Source is Control control ? CommandScope.GetContext(control) : null;
        Func<string, bool> canExecute = id => registry.CanExecute(id);
        if (BelongsToProgram(stroke, context))
        {
            var own = keymap.Bindings.Where(binding => binding.Context == context).Select(binding => binding.CommandId).ToHashSet(StringComparer.Ordinal);
            canExecute = id => own.Contains(id) && registry.CanExecute(id);
        }

        var resolution = keymap.Resolve(stroke, context, canExecute);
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

    /// <summary>
    /// No terminal e no Executar, Ctrl+letra é do programa (Ctrl+R busca no histórico, Ctrl+D é fim de
    /// entrada): só atalho do próprio contexto vale, nunca um global como o Executar do Rider no macOS.
    /// </summary>
    internal static bool BelongsToProgram(KeyStroke stroke, string? context) =>
        context is CommandContexts.Terminal or CommandContexts.Run
        && stroke.Modifiers is KeyModifiers.Control or (KeyModifiers.Control | KeyModifiers.Shift)
        && stroke.Key is >= Key.A and <= Key.Z;

    [LoggerMessage(Level = LogLevel.Debug, Message = "Atalho executou {CommandId} no contexto {Context}")]
    private static partial void LogShortcut(ILogger logger, string commandId, string? context);
}