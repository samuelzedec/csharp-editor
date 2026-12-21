using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;

namespace Csharp.Editor.App.Features.Markdown;

/// <summary>
/// Pré-visualização do Markdown com controles Avalonia (ADR-0013): recebe o <see cref="MdDocument"/>
/// já convertido e só monta os controles. Cores e fontes vêm dos tokens do tema; classes
/// <c>Md*</c> em <c>Theme/Styles.axaml</c>.
/// </summary>
internal sealed class MarkdownView : UserControl
{
    private const double MaxLineWidth = 760;

    private readonly StackPanel _blocks = new() { Classes = { "MdBlocks" } };
    private readonly Dictionary<string, (DateTime Modified, Bitmap Image)> _images = new(StringComparer.Ordinal);
    private readonly List<(int Line, Control Control)> _anchors = [];
    private string _directory = string.Empty;
    private int _generation;

    public MarkdownView()
    {
        Scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = new Border
            {
                Classes = { "MdPage" },
                MaxWidth = MaxLineWidth + 64,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Child = _blocks,
            },
        };
        Classes.Add("MarkdownPreview");
        Content = Scroller;
    }

    public ScrollViewer Scroller { get; }

    /// <summary>Link clicado (texto do <c>href</c>, sem resolver).</summary>
    public event Action<string>? LinkClicked;

    /// <summary>Blocos do topo com a linha de origem, na ordem do documento.</summary>
    public IReadOnlyList<(int Line, Control Control)> Anchors => _anchors;

    /// <summary>Altura do conteúdo, a âncora final da rolagem sincronizada.</summary>
    public double ContentHeight => _blocks.Bounds.Height;

    /// <summary>Topo de um bloco em coordenadas do conteúdo rolável.</summary>
    public double TopOf(Control control) => control.TranslatePoint(default, _blocks) is { } point ? point.Y : 0;

    public void Show(MdDocument document, string filePath)
    {
        _generation++;
        _directory = Path.GetDirectoryName(filePath) ?? string.Empty;
        _anchors.Clear();
        _blocks.Children.Clear();
        foreach (var block in document.Blocks)
        {
            var control = Build(block);
            _anchors.Add((block.Line, control));
            _blocks.Children.Add(control);
        }
    }

    /// <summary>Rola para o bloco do topo que contém a linha de origem.</summary>
    public void ScrollToLine(int line)
    {
        (int Line, Control Control)? target = null;
        foreach (var anchor in _anchors)
        {
            if (anchor.Line > line)
                break;

            target = anchor;
        }

        if (target is { } found)
            Scroller.Offset = new Vector(Scroller.Offset.X, TopOf(found.Control));
    }

    private Control Build(MdBlock block) => block switch
    {
        MdHeading heading => Text(heading.Spans, $"MdH{Math.Clamp(heading.Level, 1, 6)}"),
        MdParagraph paragraph => Text(paragraph.Spans, "MdParagraph"),
        MdList list => BuildList(list),
        MdQuote quote => new Border { Classes = { "MdQuote" }, Child = Stack(quote.Blocks) },
        MdCode code => BuildCode(code),
        MdTable table => BuildTable(table),
        MdImage image => BuildImage(image),
        MdRule => new Border { Classes = { "MdRule" } },
        _ => new TextBlock(),
    };

    private StackPanel Stack(IReadOnlyList<MdBlock> blocks)
    {
        var panel = new StackPanel { Classes = { "MdBlocks" } };
        foreach (var block in blocks)
            panel.Children.Add(Build(block));

        return panel;
    }

    private MarkdownTextBlock Text(IReadOnlyList<MdSpan> spans, string cssClass)
    {
        var block = new MarkdownTextBlock { Classes = { cssClass } };
        block.LinkClicked += href => LinkClicked?.Invoke(href);
        var inlines = new InlineCollection();
        var offset = 0;
        foreach (var span in spans)
        {
            var run = new Run(span.Text);
            if (span.Style.HasFlag(MdStyle.Bold))
                run.FontWeight = FontWeight.Bold;

            if (span.Style.HasFlag(MdStyle.Italic))
                run.FontStyle = FontStyle.Italic;

            if (span.Style.HasFlag(MdStyle.Strike))
                run.TextDecorations = TextDecorations.Strikethrough;

            if (span.Style.HasFlag(MdStyle.Code))
            {
                run.FontFamily = Resource<FontFamily>("Font.Code") ?? FontFamily.Default;
                run.Background = Resource<IBrush>("Editor.Background.Hover");
            }

            if (span.Link is { } href)
            {
                run.Foreground = Resource<IBrush>("Editor.Accent");
                run.TextDecorations = TextDecorations.Underline;
                block.AddLink(offset, span.Text.Length, href);
            }

            inlines.Add(run);
            offset += span.Text.Length;
        }

        block.Inlines = inlines;
        return block;
    }

    private Grid BuildList(MdList list)
    {
        var grid = new Grid { Classes = { "MdList" }, ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        for (var i = 0; i < list.Items.Count; i++)
        {
            var item = list.Items[i];
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Control marker = item.Checked is { } isChecked
                ? new CheckBox { Classes = { "MdTask" }, IsChecked = isChecked, IsHitTestVisible = false, Focusable = false }
                : new TextBlock { Classes = { "MdMarker" }, Text = list.Ordered ? $"{list.Start + i}." : "•" };
            var content = Stack(item.Blocks);
            Grid.SetRow(marker, i);
            Grid.SetRow(content, i);
            Grid.SetColumn(content, 1);
            grid.Children.Add(marker);
            grid.Children.Add(content);
        }

        return grid;
    }

    private Border BuildCode(MdCode code)
    {
        var text = new SelectableTextBlock { Classes = { "MdCodeText" } };
        var inlines = new InlineCollection();
        var lines = code.Highlighted ?? [.. code.Code.Split('\n').Select(line => (IReadOnlyList<CodeToken>)[new CodeToken(line, null)])];
        for (var i = 0; i < lines.Count; i++)
        {
            if (i > 0)
                inlines.Add(new Run("\n"));

            foreach (var token in lines[i])
            {
                var run = new Run(token.Text);
                if (token.Color is { } color && Color.TryParse(color, out var parsed))
                    run.Foreground = new SolidColorBrush(parsed);

                if (token.Bold)
                    run.FontWeight = FontWeight.Bold;

                if (token.Italic)
                    run.FontStyle = FontStyle.Italic;

                inlines.Add(run);
            }
        }

        text.Inlines = inlines;
        return new Border
        {
            Classes = { "MdCode" },
            Child = new ScrollViewer
            {
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                Content = text,
            },
        };
    }

    private Border BuildTable(MdTable table)
    {
        var columns = Math.Max(table.Alignments.Count, table.Header.Concat(table.Rows).Select(row => row.Count).DefaultIfEmpty(0).Max());
        var grid = new Grid { Classes = { "MdTable" } };
        for (var c = 0; c < columns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));

        var rows = table.Header.Select(row => (Row: row, Header: true)).Concat(table.Rows.Select(row => (Row: row, Header: false))).ToList();
        for (var r = 0; r < rows.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var c = 0; c < columns; c++)
            {
                var spans = c < rows[r].Row.Count ? rows[r].Row[c] : [];
                var text = Text(spans, rows[r].Header ? "MdTableHeader" : "MdTableText");
                text.TextAlignment = (c < table.Alignments.Count ? table.Alignments[c] : MdAlignment.Left) switch
                {
                    MdAlignment.Center => TextAlignment.Center,
                    MdAlignment.Right => TextAlignment.Right,
                    _ => TextAlignment.Left,
                };
                var cell = new Border { Classes = { "MdTableCell" }, Child = text };
                if (rows[r].Header)
                    cell.Classes.Add("Header");

                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }

        return new Border
        {
            Classes = { "MdTableFrame" },
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new ScrollViewer
            {
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                Content = grid,
            },
        };
    }

    /// <summary>Imagem relativa: lida do disco fora da UI thread (com cache); remota ou ausente: texto alternativo.</summary>
    private Control BuildImage(MdImage image)
    {
        var fallback = Text([new MdSpan(string.IsNullOrWhiteSpace(image.Alt) ? image.Source : image.Alt, MdStyle.Italic, image.Source)], "MdImageAlt");
        if (MarkdownLinks.Resolve(image.Source, Path.Combine(_directory, "_.md")) is not LinkTarget.File { Path: var path })
            return fallback;

        var host = new ContentControl { Content = fallback };
        _ = LoadImageAsync(host, path, _generation);
        return host;
    }

    private async Task LoadImageAsync(ContentControl host, string path, int generation)
    {
        try
        {
            var modified = await Task.Run(() => File.Exists(path) ? File.GetLastWriteTimeUtc(path) : (DateTime?)null);
            if (modified is not { } stamp)
                return;

            if (!_images.TryGetValue(path, out var cached) || cached.Modified != stamp)
            {
                var bitmap = await Task.Run(() => new Bitmap(path));
                _images[path] = cached = (stamp, bitmap);
            }

            if (generation == _generation)
                host.Content = new Image { Classes = { "MdImage" }, Source = cached.Image, Stretch = Stretch.Uniform, MaxWidth = cached.Image.Size.Width };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
        }
    }

    private static T? Resource<T>(string key)
        where T : class =>
        Application.Current is { } app && app.TryGetResource(key, ThemeVariant.Dark, out var value) ? value as T : null;
}