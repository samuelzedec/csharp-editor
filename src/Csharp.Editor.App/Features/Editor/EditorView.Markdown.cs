using System.ComponentModel;
using System.Text.RegularExpressions;

using Avalonia.Controls;
using Avalonia.Threading;

using Csharp.Editor.App.Features.Markdown;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>
/// Abas Markdown (E8): modo Editor / Dividido / Pré-visualização, pré-visualização ao vivo, rolagem
/// sincronizada no Dividido e links (relativo abre no editor, <c>http(s)</c> no navegador).
/// </summary>
internal sealed partial class EditorView
{
    private MarkdownPreviewViewModel? _shownPreview;
    private bool _pointerOverPreview;
    private bool _syncingEditor;
    private bool _syncingPreview;
    private int? _pendingPreviewLine;

    private void InitializeMarkdown()
    {
        Preview.LinkClicked += href => _ = OpenLinkAsync(href);
        Preview.PointerEntered += (_, _) => _pointerOverPreview = true;
        Preview.PointerExited += (_, _) => _pointerOverPreview = false;
        Preview.Scroller.ScrollChanged += (_, _) =>
        {
            if (_pointerOverPreview && !_syncingPreview)
                SyncEditorFromPreview();
        };
        Editor.TextArea.TextView.ScrollOffsetChanged += (_, _) =>
        {
            if (!_pointerOverPreview && !_syncingEditor)
                SyncPreviewFromEditor();
        };
    }

    private void ShowMarkdown(EditorDocumentViewModel? document)
    {
        if (_shownPreview is not null)
            _shownPreview.PropertyChanged -= OnPreviewPropertyChanged;

        _shownPreview = document?.Markdown;
        _pendingPreviewLine = null;
        if (_shownPreview is { } preview)
        {
            preview.PropertyChanged += OnPreviewPropertyChanged;
            ShowRendered(preview);
        }

    }

    private void OnPreviewPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_shownPreview is not { } preview)
            return;

        if (e.PropertyName == nameof(MarkdownPreviewViewModel.Mode))
            ApplyMarkdownMode();
        else if (e.PropertyName == nameof(MarkdownPreviewViewModel.Rendered))
            ShowRendered(preview);
    }

    /// <summary>Com uma edição do Claude em revisão, o diff ocupa a aba qualquer que seja o modo escolhido.</summary>
    private void ApplyMarkdownMode()
    {
        var mode = _shownDocument?.Review is null ? _shownPreview?.Mode ?? MarkdownMode.Editor : MarkdownMode.Editor;
        var columns = EditorHost.ColumnDefinitions;
        columns[0].Width = mode == MarkdownMode.Preview ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        columns[1].Width = mode == MarkdownMode.Split ? new GridLength(1) : new GridLength(0);
        columns[2].Width = mode == MarkdownMode.Editor ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        Editor.IsVisible = mode != MarkdownMode.Preview;
        PreviewSplitter.IsVisible = mode == MarkdownMode.Split;
        Preview.IsVisible = mode != MarkdownMode.Editor;
        ModeEditor.Classes.Set("Active", mode == MarkdownMode.Editor);
        ModeSplit.Classes.Set("Active", mode == MarkdownMode.Split);
        ModePreview.Classes.Set("Active", mode == MarkdownMode.Preview);
        if (mode == MarkdownMode.Split)
            Dispatcher.UIThread.Post(SyncPreviewFromEditor, DispatcherPriority.Background);
    }

    private void ShowRendered(MarkdownPreviewViewModel preview)
    {
        _syncingPreview = true;
        Preview.Show(preview.Rendered, preview.FilePath);
        Dispatcher.UIThread.Post(() =>
        {
            if (_pendingPreviewLine is { } line && preview.Rendered.Blocks.Count > 0)
            {
                _pendingPreviewLine = null;
                Preview.ScrollToLine(line);
            }
            else if (preview.Mode == MarkdownMode.Split)
            {
                SyncPreviewFromEditor();
            }

            Dispatcher.UIThread.Post(() => _syncingPreview = false, DispatcherPriority.Background);
        }, DispatcherPriority.Background);
    }

    /// <summary>Âncoras dos dois lados: topo de cada bloco do topo e, por último, o fim do conteúdo.</summary>
    private (double[] Editor, double[] Preview)? Anchors()
    {
        if (_shownPreview is not { Mode: MarkdownMode.Split } || Preview.Anchors.Count == 0 || Editor.Document is not { } document)
            return null;

        var textView = Editor.TextArea.TextView;
        textView.EnsureVisualLines();
        var editor = Preview.Anchors
            .Select(anchor => textView.GetVisualTopByDocumentLine(Math.Clamp(anchor.Line + 1, 1, document.LineCount)))
            .Append(textView.DocumentHeight);
        var preview = Preview.Anchors.Select(anchor => Preview.TopOf(anchor.Control)).Append(Preview.ContentHeight);
        return (ScrollSync.Monotonic(editor), ScrollSync.Monotonic(preview));
    }

    private void SyncPreviewFromEditor()
    {
        if (Anchors() is not { } anchors)
            return;

        var scroller = Preview.Scroller;
        var target = ScrollSync.Map(Editor.TextArea.TextView.VerticalOffset, anchors.Editor, anchors.Preview);
        _syncingPreview = true;
        scroller.Offset = new Avalonia.Vector(scroller.Offset.X, Math.Clamp(target, 0, Math.Max(0, scroller.Extent.Height - scroller.Viewport.Height)));
        Dispatcher.UIThread.Post(() => _syncingPreview = false, DispatcherPriority.Background);
    }

    private void SyncEditorFromPreview()
    {
        if (Anchors() is not { } anchors)
            return;

        var target = ScrollSync.Map(Preview.Scroller.Offset.Y, anchors.Preview, anchors.Editor);
        _syncingEditor = true;
        Editor.ScrollToVerticalOffset(Math.Max(0, target));
        Dispatcher.UIThread.Post(() => _syncingEditor = false, DispatcherPriority.Background);
    }

    private async Task OpenLinkAsync(string href)
    {
        if (_shownDocument is not { } document || _viewModel is null)
            return;

        switch (MarkdownLinks.Resolve(href, document.FilePath))
        {
            case LinkTarget.External external:
                if (TopLevel.GetTopLevel(this)?.Launcher is { } launcher)
                    await launcher.LaunchUriAsync(external.Uri);

                break;
            case LinkTarget.Heading heading:
                await GoToLineAsync(document, document.Markdown?.Rendered.LineOfAnchor(heading.Anchor));
                break;
            case LinkTarget.File file:
                if (await _viewModel.OpenAsync(file.Path) is not { } opened || file.Anchor is not { } anchor)
                    break;

                int? line;
                if (opened.Markdown is null)
                {
                    line = LineAnchor().Match(anchor) is { Success: true } match ? int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) - 1 : null;
                }
                else
                {
                    var text = opened.Document.Text;
                    line = await Task.Run(() => MarkdownParser.Parse(text).LineOfAnchor(anchor));
                }

                await GoToLineAsync(opened, line);
                break;
        }
    }

    /// <summary>Leva o editor (e a pré-visualização, se visível) até a linha de um título.</summary>
    private async Task GoToLineAsync(EditorDocumentViewModel document, int? line)
    {
        if (line is not { } target || _viewModel is null)
            return;

        await _viewModel.OpenAsync(document.FilePath, new TextPosition(target, 0));
        if (document.Markdown is not { IsPreviewVisible: true })
            return;

        if (ReferenceEquals(_shownPreview, document.Markdown) && Preview.Anchors.Count > 0)
            Preview.ScrollToLine(target);
        else
            _pendingPreviewLine = target;
    }

    /// <summary>Âncora de linha no estilo do GitHub (<c>#L42</c>) para links a arquivos de código.</summary>
    [GeneratedRegex(@"^L(\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex LineAnchor();
}