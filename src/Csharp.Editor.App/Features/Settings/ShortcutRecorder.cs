using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

using Csharp.Editor.App.Features.Commands;

namespace Csharp.Editor.App.Features.Settings;

/// <summary>
/// Campo que grava a tecla pressionada (inclusive Tab e Esc) para o editor de atalhos. É captura de
/// entrada, não atalho: nenhuma ação roda daqui, só o registro da tecla no view model.
/// </summary>
internal sealed class ShortcutRecorder : TextBox
{
    public static readonly StyledProperty<bool> IsSearchProperty = AvaloniaProperty.Register<ShortcutRecorder, bool>(nameof(IsSearch));

    public ShortcutRecorder()
    {
        IsReadOnly = true;
        AddHandler(KeyDownEvent, OnRecord, RoutingStrategies.Tunnel);
    }

    /// <summary>Grava a tecla da busca (em vez do novo atalho).</summary>
    public bool IsSearch
    {
        get => GetValue(IsSearchProperty);
        set => SetValue(IsSearchProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(TextBox);

    private void OnRecord(object? sender, KeyEventArgs e)
    {
        if (KeyStroke.IsModifierKey(e.Key) || DataContext is not ShortcutsEditorViewModel editor)
            return;

        e.Handled = true;
        var stroke = new KeyStroke(e.Key, e.KeyModifiers);
        if (IsSearch)
            editor.RecordSearch(stroke);
        else
            editor.RecordNew(stroke);
    }
}