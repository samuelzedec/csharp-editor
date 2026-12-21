using Avalonia;
using Avalonia.Controls;

namespace Csharp.Editor.App.Features.Commands;

/// <summary>
/// Marca a região da UI com o contexto de foco do keymap (<see cref="CommandContexts"/>).
/// Herdado pela árvore: o controle focado usa o contexto do ancestral mais próximo.
/// </summary>
internal sealed class CommandScope : AvaloniaObject
{
    public static readonly AttachedProperty<string?> ContextProperty =
        AvaloniaProperty.RegisterAttached<CommandScope, Control, string?>("Context", inherits: true);

    public static string? GetContext(Control control) => control.GetValue(ContextProperty);

    public static void SetContext(Control control, string? value) => control.SetValue(ContextProperty, value);
}