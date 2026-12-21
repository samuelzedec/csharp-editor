using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace Csharp.Editor.App.Features.Markdown;

/// <summary>
/// Texto selecionável da pré-visualização com links: guarda o intervalo de caracteres de cada link e
/// acha o link pelo hit test do layout (quebra de linha funciona, ao contrário de um botão embutido).
/// </summary>
internal sealed class MarkdownTextBlock : SelectableTextBlock
{
    private static readonly Cursor Hand = new(StandardCursorType.Hand);
    private readonly List<(int Start, int Length, string Href)> _links = [];

    public MarkdownTextBlock()
    {
        AddHandler(PointerReleasedEvent, OnReleased, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
    }

    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

    public event Action<string>? LinkClicked;

    public void AddLink(int start, int length, string href) => _links.Add((start, length, href));

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Cursor = LinkAt(e.GetPosition(this)) is null ? null : Hand;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left || SelectionStart != SelectionEnd || LinkAt(e.GetPosition(this)) is not { } href)
            return;

        LinkClicked?.Invoke(href);
        e.Handled = true;
    }

    private string? LinkAt(Point point)
    {
        if (_links.Count == 0)
            return null;

        var hit = TextLayout.HitTestPoint(point - new Point(Padding.Left, Padding.Top));
        if (!hit.IsInside)
            return null;

        var index = hit.TextPosition;
        foreach (var (start, length, href) in _links)
        {
            if (index >= start && index < start + length)
                return href;
        }

        return null;
    }
}