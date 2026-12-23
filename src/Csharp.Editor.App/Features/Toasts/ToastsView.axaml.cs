using Avalonia.Controls;
using Avalonia.Input;

namespace Csharp.Editor.App.Features.Toasts;

internal sealed partial class ToastsView : UserControl
{
    public ToastsView() => InitializeComponent();

    private void OnPointerEntered(object? sender, PointerEventArgs e) => Hold(sender, true);

    private void OnPointerExited(object? sender, PointerEventArgs e) => Hold(sender, false);

    private static void Hold(object? sender, bool held)
    {
        if (sender is Control { DataContext: Toast toast })
            toast.IsHeld = held;
    }
}