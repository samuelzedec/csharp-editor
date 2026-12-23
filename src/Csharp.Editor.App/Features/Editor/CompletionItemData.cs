using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Language;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>
/// Item do popup de completion. A descrição (detalhe + documentação) é pedida ao servidor
/// (<c>completionItem/resolve</c>) só quando o item é exibido selecionado.
/// </summary>
internal sealed class CompletionItemData(
    CompletionEntry entry,
    double priority,
    Func<CompletionEntry, CancellationToken, Task<Result<CompletionEntry>>> resolve,
    CancellationToken cancellationToken) : ICompletionData
{
    private TextBlock? _description;

    public CompletionEntry Entry { get; private set; } = entry;

    public IImage? Image => CompletionIcons.For(Entry.Kind);

    public string Text => Entry.EffectiveFilterText;

    public object Content => Entry.Label;

    public double Priority => priority;

    public object Description
    {
        get
        {
            if (_description is not null)
                return _description;

            _description = new TextBlock { Text = Describe(Entry), TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
            _ = ResolveAsync(_description);
            return _description;
        }
    }

    /// <summary>
    /// Insere o texto do item e, quando o servidor só calcula a edição ao aceitar (tag de comentário de
    /// documentação, <c>override</c>), aplica a edição do resolve: na hora se já veio, senão quando chegar.
    /// </summary>
    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
    {
        var start = completionSegment.Offset;
        var text = Entry.EffectiveInsertText;
        textArea.Document.Replace(completionSegment, text);
        var end = start + text.Length;
        if (Entry.Edit is { } edit)
            textArea.Caret.Offset = ServerEdits.ApplyAccepted(textArea.Document, edit, start, end);
        else if (Entry.ResolveHandle is not null)
            _ = ApplyWhenResolvedAsync(textArea, start, end);
    }

    private async Task ApplyWhenResolvedAsync(TextArea textArea, int start, int end)
    {
        var (document, length) = (textArea.Document, textArea.Document.TextLength);
        try
        {
            var resolved = await resolve(Entry, cancellationToken);
            if (resolved.IsFailure || resolved.Value.Edit is not { } edit)
                return;

            Entry = resolved.Value;
            Dispatcher.UIThread.Post(() =>
            {
                if (ReferenceEquals(textArea.Document, document) && document.TextLength == length && textArea.Caret.Offset == end)
                    textArea.Caret.Offset = ServerEdits.ApplyAccepted(document, edit, start, end);
            });
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task ResolveAsync(TextBlock target)
    {
        try
        {
            var resolved = await resolve(Entry, cancellationToken);
            if (resolved.IsFailure)
                return;

            Entry = resolved.Value;
            Dispatcher.UIThread.Post(() => target.Text = Describe(Entry));
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static string Describe(CompletionEntry entry) =>
        string.Join("\n\n", new[] { entry.Detail, entry.Documentation }.Where(text => !string.IsNullOrWhiteSpace(text)));
}