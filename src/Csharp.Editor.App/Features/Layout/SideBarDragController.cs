using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Csharp.Editor.App.Features.Layout;

/// <summary>
/// Arrasto dos ícones da barra lateral (Fase 1D, E6). Depois de <see cref="Threshold"/> pixels o clique vira
/// arrasto: o ponteiro passa para a barra (o botão não dispara), a barra recebe o foco para o <c>Esc</c> do
/// keymap cancelar (contexto <c>sideBar</c>) e uma linha mostra a fenda onde o ícone vai cair, em qualquer grupo.
/// </summary>
internal sealed class SideBarDragController
{
    public const double Threshold = 5;

    private readonly Control _bar;
    private readonly Visual _surface;
    private readonly ItemsControl _top;
    private readonly ItemsControl _bottom;
    private readonly Control _indicator;
    private readonly Callbacks _callbacks;

    private SideBarItem? _pressed;
    private Control? _pressedContainer;
    private Point _start;
    private bool _dragging;
    private IInputElement? _previousFocus;
    private IPointer? _pointer;
    private (SideBarGroup Group, int Index)? _target;

    /// <summary>O que a barra pede ao view model: começar, soltar e cancelar o arrasto.</summary>
    public sealed record Callbacks(Action Begin, Action<string, SideBarGroup, int> Drop, Action Cancel);

    public SideBarDragController(Control bar, Visual surface, ItemsControl top, ItemsControl bottom, Control indicator, Callbacks callbacks)
    {
        (_bar, _surface, _top, _bottom, _indicator, _callbacks) = (bar, surface, top, bottom, indicator, callbacks);
        bar.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        bar.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        bar.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        bar.AddHandler(InputElement.PointerCaptureLostEvent, OnCaptureLost, RoutingStrategies.Direct | RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>Cancelamento vindo de fora (o comando do <c>Esc</c>): nada muda de lugar.</summary>
    public void Cancel() => Finish(drop: false);

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(_bar).Properties.IsLeftButtonPressed || e.Source is not Visual source)
            return;

        var button = source.FindAncestorOfType<Button>(includeSelf: true);
        if (button?.DataContext is not SideBarItem item)
            return;

        (_pressed, _pressedContainer, _start) = (item, button, e.GetPosition(_surface));
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_pressed is null)
            return;

        var position = e.GetPosition(_surface);
        if (!_dragging)
        {
            if (Math.Abs(position.Y - _start.Y) < Threshold && Math.Abs(position.X - _start.X) < Threshold)
                return;

            Start(e.Pointer);
        }

        ShowTarget(position.Y);
        e.Handled = true;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging)
        {
            (_pressed, _pressedContainer) = (null, null);
            return;
        }

        ShowTarget(e.GetPosition(_surface).Y);
        e.Handled = true;
        Finish(drop: true);
    }

    private void OnCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_dragging && ReferenceEquals(e.Source, _bar))
            Finish(drop: false);
    }

    private void Start(IPointer pointer)
    {
        (_dragging, _pointer) = (true, pointer);
        _previousFocus = TopLevel.GetTopLevel(_bar)?.FocusManager?.GetFocusedElement();
        _callbacks.Begin();
        pointer.Capture(_bar);
        _bar.Focusable = true;
        _bar.Focus();
        _bar.Cursor = new Cursor(StandardCursorType.DragMove);
        if (_pressedContainer is not null)
            _pressedContainer.Opacity = 0.4;
    }

    private void Finish(bool drop)
    {
        if (!_dragging)
            return;

        var (item, target) = (_pressed, _target);
        _dragging = false;
        (_pressed, _target) = (null, null);
        _indicator.IsVisible = false;
        _bar.Cursor = null;
        _bar.Focusable = false;
        if (_pressedContainer is not null)
            _pressedContainer.ClearValue(Visual.OpacityProperty);

        _pressedContainer = null;
        if (_pointer?.Captured == _bar)
            _pointer.Capture(null);

        _pointer = null;

        if (drop && item is not null && target is { } slot)
            _callbacks.Drop(item.CommandId, slot.Group, slot.Index);
        else
            _callbacks.Cancel();

        if (_previousFocus is InputElement { IsEffectivelyVisible: true } previous)
            previous.Focus();

        _previousFocus = null;
    }

    /// <summary>Escolhe o grupo pela metade do vão entre eles e a fenda pelo centro de cada ícone.</summary>
    private void ShowTarget(double y)
    {
        var top = Slots(_top);
        var bottom = Slots(_bottom);
        var topEnd = top.Count > 0 ? top[^1].Bottom : Origin(_top);
        var bottomStart = bottom.Count > 0 ? bottom[0].Top : Origin(_bottom);
        var (group, slots, empty) = y < (topEnd + bottomStart) / 2
            ? (SideBarGroup.Top, top, Origin(_top))
            : (SideBarGroup.Bottom, bottom, Origin(_bottom));

        var index = slots.Count(slot => (slot.Top + slot.Bottom) / 2 < y);
        var line = slots.Count == 0 ? empty : index < slots.Count ? slots[index].Top : slots[^1].Bottom;
        _target = (group, index);
        Canvas.SetTop(_indicator, line - (_indicator.Height / 2));
        Canvas.SetLeft(_indicator, (_surface.Bounds.Width - _indicator.Width) / 2);
        _indicator.IsVisible = true;
    }

    private List<(double Top, double Bottom)> Slots(ItemsControl items)
    {
        var slots = new List<(double, double)>();
        for (var index = 0; index < items.ItemCount; index++)
        {
            if (items.ContainerFromIndex(index) is not { } container || container.TranslatePoint(default, _surface) is not { } origin)
                continue;

            slots.Add((origin.Y, origin.Y + container.Bounds.Height));
        }

        return slots;
    }

    private double Origin(Visual items) => items.TranslatePoint(default, _surface)?.Y ?? 0;
}