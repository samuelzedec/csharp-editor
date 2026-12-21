using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.App.Features.Markdown;

/// <summary>Como uma aba <c>.md</c> é mostrada (E8): só o texto, lado a lado ou só a pré-visualização.</summary>
internal enum MarkdownMode
{
    Editor,
    Split,
    Preview,
}

/// <summary>
/// Pré-visualização de uma aba Markdown: a cada lote de mudanças, espera <see cref="Delay"/> sem
/// digitação, copia o texto (UI thread) e converte fora da UI thread. Resultado de um texto que já
/// mudou de novo é descartado. No modo <see cref="MarkdownMode.Editor"/> não converte nada.
/// </summary>
internal sealed partial class MarkdownPreviewViewModel : ObservableObject
{
    public static readonly TimeSpan DefaultDelay = TimeSpan.FromMilliseconds(150);

    private readonly EditorDocumentViewModel _document;
    private readonly Func<string, MdDocument> _render;
    private CancellationTokenSource? _pending;
    private bool _stale = true;

    public MarkdownPreviewViewModel(EditorDocumentViewModel document, MarkdownMode mode, Func<string, MdDocument>? render = null)
    {
        _document = document;
        _render = render ?? (text => MarkdownParser.Parse(text, CodeHighlighter.Shared.Highlight));

        // Com a pré-visualização visível, a mudança de modo já começa a primeira conversão.
        Mode = mode;
        document.ChangesReady += OnChangesReady;
    }

    public static bool Supports(string extension) => extension is ".md" or ".markdown";

    public TimeSpan Delay { get; set; } = DefaultDelay;

    /// <summary>Conversão em andamento (para os testes esperarem).</summary>
    public Task Refresh { get; private set; } = Task.CompletedTask;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPreviewVisible), nameof(IsEditorVisible))]
    public partial MarkdownMode Mode { get; set; }

    public bool IsPreviewVisible => Mode != MarkdownMode.Editor;

    public bool IsEditorVisible => Mode != MarkdownMode.Preview;

    [ObservableProperty]
    public partial MdDocument Rendered { get; private set; } = MdDocument.Empty;

    /// <summary>Pasta do arquivo, base dos links e imagens relativos.</summary>
    public string FilePath => _document.FilePath;

    public MarkdownMode Next() => Mode switch
    {
        MarkdownMode.Editor => MarkdownMode.Split,
        MarkdownMode.Split => MarkdownMode.Preview,
        _ => MarkdownMode.Editor,
    };

    public void Detach()
    {
        _document.ChangesReady -= OnChangesReady;
        _pending?.Cancel();
    }

    partial void OnModeChanged(MarkdownMode value)
    {
        if (value != MarkdownMode.Editor && _stale)
            Refresh = RenderAsync(TimeSpan.Zero);
    }

    private void OnChangesReady(EditorDocumentViewModel document, int version, IReadOnlyList<TextChange> changes)
    {
        _stale = true;
        if (IsPreviewVisible)
            Refresh = RenderAsync(Delay);
    }

    private async Task RenderAsync(TimeSpan delay)
    {
        _pending?.Cancel();
        var pending = _pending = new CancellationTokenSource();
        try
        {
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, pending.Token);

            var text = _document.Document.Text;
            _stale = false;
            var rendered = await Task.Run(() => _render(text), pending.Token);
            if (!pending.IsCancellationRequested)
                Rendered = rendered;
        }
        catch (OperationCanceledException)
        {
        }
    }
}