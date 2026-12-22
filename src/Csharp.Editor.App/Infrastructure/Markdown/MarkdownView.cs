using System.Globalization;
using System.Windows.Input;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Csharp.Editor.App.Infrastructure.Markdown;

/// <summary>
/// Mostra Markdown com controles Avalonia. O texto é lido e realçado fora da UI thread; ao mudar, só os
/// blocos diferentes são refeitos. Estilos em <c>Theme/Markdown.axaml</c>.
/// </summary>
internal sealed class MarkdownView : Decorator
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<MarkdownView, string?>(nameof(Text));

    public static readonly StyledProperty<ICommand?> LinkCommandProperty = AvaloniaProperty.Register<MarkdownView, ICommand?>(nameof(LinkCommand));

    private readonly StackPanel _panel = new() { Classes = { "Markdown" } };
    private readonly List<string> _sources = [];
    private bool _isRendering;

    public MarkdownView() => Child = _panel;

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Executado ao clicar num link, com o endereço como parâmetro.</summary>
    public ICommand? LinkCommand
    {
        get => GetValue(LinkCommandProperty);
        set => SetValue(LinkCommandProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty && !_isRendering)
            _ = RenderAsync();
    }

    /// <summary>Um de cada vez: mudanças que chegam durante a leitura entram na volta seguinte.</summary>
    private async Task RenderAsync()
    {
        _isRendering = true;
        try
        {
            string? rendered;
            do
            {
                rendered = Text;
                var text = rendered ?? string.Empty;
                Show(await Task.Run(() => MarkdownParser.Parse(text)));
            }
            while (!string.Equals(rendered, Text, StringComparison.Ordinal));
        }
        finally
        {
            _isRendering = false;
        }
    }

    private void Show(IReadOnlyList<MarkdownBlock> blocks)
    {
        for (var i = 0; i < blocks.Count; i++)
        {
            if (i < _sources.Count)
            {
                if (_sources[i] == blocks[i].Source)
                    continue;

                _sources[i] = blocks[i].Source;
                _panel.Children[i] = Build(blocks[i]);
                continue;
            }

            _sources.Add(blocks[i].Source);
            _panel.Children.Add(Build(blocks[i]));
        }

        if (_sources.Count > blocks.Count)
        {
            _panel.Children.RemoveRange(blocks.Count, _sources.Count - blocks.Count);
            _sources.RemoveRange(blocks.Count, _sources.Count - blocks.Count);
        }
    }

    private Control Build(MarkdownBlock block) => block switch
    {
        MarkdownHeading heading => TextOf(heading.Spans, "MarkdownHeading", $"H{Math.Min(heading.Level, 4)}"),
        MarkdownParagraph paragraph => TextOf(paragraph.Spans, "MarkdownText"),
        MarkdownCode code => CodeOf(code),
        MarkdownList list => ListOf(list),
        MarkdownQuote quote => new Border { Classes = { "MarkdownQuote" }, Child = Stack(quote.Blocks) },
        MarkdownTable table => TableOf(table),
        _ => new Border { Classes = { "MarkdownRule" } },
    };

    private StackPanel Stack(IReadOnlyList<MarkdownBlock> blocks)
    {
        var panel = new StackPanel { Classes = { "Markdown" } };
        foreach (var block in blocks)
            panel.Children.Add(Build(block));

        return panel;
    }

    private MarkdownTextBlock TextOf(IReadOnlyList<MarkdownSpan> spans, params ReadOnlySpan<string> classes)
    {
        var text = new MarkdownTextBlock(this, spans);
        foreach (var name in classes)
            text.Classes.Add(name);

        return text;
    }

    private Grid ListOf(MarkdownList list)
    {
        var grid = new Grid { Classes = { "MarkdownList" }, ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        for (var i = 0; i < list.Items.Count; i++)
        {
            var item = list.Items[i];
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var marker = new TextBlock
            {
                Classes = { "MarkdownMarker" },
                Text = item.IsDone switch { true => "☑", false => "☐", _ => list.Start is { } start ? $"{(start + i).ToString(CultureInfo.InvariantCulture)}." : "•" },
            };
            var content = Stack(item.Blocks);
            Grid.SetRow(marker, i);
            Grid.SetRow(content, i);
            Grid.SetColumn(content, 1);
            grid.Children.Add(marker);
            grid.Children.Add(content);
        }

        return grid;
    }

    private ScrollViewer TableOf(MarkdownTable table)
    {
        var grid = new Grid();
        for (var row = 0; row < table.Rows.Count; row++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var column = 0; column < table.Rows[row].Count; column++)
            {
                if (column >= grid.ColumnDefinitions.Count)
                    grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));

                var cell = new Border { Classes = { "MarkdownCell" }, Child = TextOf(table.Rows[row][column], "MarkdownText") };
                if (row == 0)
                    cell.Classes.Add("Header");

                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, column);
                grid.Children.Add(cell);
            }
        }

        return new ScrollViewer { Classes = { "MarkdownTable" }, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Content = grid };
    }

    private static Border CodeOf(MarkdownCode code)
    {
        var copy = new Button { Classes = { "MarkdownCopy" }, Content = "Copiar", HorizontalAlignment = HorizontalAlignment.Right };
        copy.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(copy)?.Clipboard is not { } clipboard)
                return;

            await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, code.Code);
            copy.Content = "Copiado";
        };

        var header = new Panel { Classes = { "MarkdownCodeHeader" }, Children = { new TextBlock { Text = code.Language ?? "texto" }, copy } };
        var text = new SelectableTextBlock { Classes = { "MarkdownCode" } };
        foreach (var span in code.Spans)
        {
            var run = new Run(span.Text);
            if (span.Color is { } value && Color.TryParse(value, out var color))
                run.Foreground = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(color);

            text.Inlines!.Add(run);
        }

        DockPanel.SetDock(header, Dock.Top);
        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = text };
        return new Border { Classes = { "MarkdownCodeBlock" }, Child = new DockPanel { Children = { header, scroll } } };
    }

    /// <summary>
    /// Parágrafo selecionável. O link é um trecho do próprio texto, e não um controle embutido, para a
    /// seleção e a quebra de linha continuarem normais.
    /// </summary>
    private sealed class MarkdownTextBlock : SelectableTextBlock
    {
        private static readonly Cursor Hand = new(StandardCursorType.Hand);
        private readonly MarkdownView _owner;
        private readonly List<(int Start, int End, string Url)> _links = [];

        public MarkdownTextBlock(MarkdownView owner, IReadOnlyList<MarkdownSpan> spans)
        {
            _owner = owner;
            var position = 0;
            foreach (var span in spans)
            {
                var run = new Run(span.Text);
                if (span.Style.HasFlag(MarkdownStyle.Bold))
                    run.FontWeight = FontWeight.SemiBold;
                if (span.Style.HasFlag(MarkdownStyle.Italic))
                    run.FontStyle = FontStyle.Italic;
                if (span.Style.HasFlag(MarkdownStyle.Strikethrough))
                    run.TextDecorations = Avalonia.Media.TextDecorations.Strikethrough;
                if (span.Style.HasFlag(MarkdownStyle.Code))
                    run.Classes.Add("Code");
                if (span.Link is { } url)
                {
                    run.Classes.Add("Link");
                    _links.Add((position, position + span.Text.Length, url));
                }

                position += span.Text.Length;
                Inlines!.Add(run);
            }
        }

        protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

        private string? LinkAt(PointerEventArgs e)
        {
            if (_links.Count == 0)
                return null;

            var hit = TextLayout.HitTestPoint(e.GetPosition(this) - new Point(Padding.Left, Padding.Top));
            return hit.IsInside ? _links.FirstOrDefault(link => hit.TextPosition >= link.Start && hit.TextPosition < link.End).Url : null;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (_links.Count > 0)
                Cursor = LinkAt(e) is null ? null : Hand;
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (SelectionStart == SelectionEnd && LinkAt(e) is { } url && _owner.LinkCommand is { } command && command.CanExecute(url))
                command.Execute(url);
        }
    }
}