using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Core.Agent;
using Csharp.Editor.Core.Editing;

namespace Csharp.Editor.App.Features.Claude;

/// <summary>
/// Leva cada edição pedida pelo Claude ao editor, uma por vez, e espera a decisão. Depois de aceita, o
/// diff continua na aba até o agente gravar, para o texto antigo não piscar no meio. Uma fila só para todas
/// as conversas: cada edição sabe de qual veio. Tudo na UI thread.
/// </summary>
internal sealed partial class EditReviewQueue : ObservableObject
{
    private readonly EditorWorkspaceViewModel editor;
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly Dictionary<string, Shown> _applying = new(StringComparer.Ordinal);
    private Shown? _shown;
    private int _waiting;

    public EditReviewQueue(EditorWorkspaceViewModel editor)
    {
        this.editor = editor;
        editor.Tabs.CollectionChanged += (_, _) =>
        {
            if (_shown is { } shown && !editor.Tabs.Contains(shown.Tab))
                Reject();
        };
    }

    /// <summary>Edição à espera de decisão, no editor.</summary>
    [ObservableProperty]
    public partial EditReview? Current { get; private set; }

    /// <summary>
    /// Mostra o diff e espera. Devolve nulo se não der para montar o diff (arquivo binário, trecho que não
    /// está no arquivo): quem chamou pede a aprovação de outro jeito.
    /// </summary>
    /// <param name="owner">Conversa que pediu; só ela encerra os diffs dela.</param>
    /// <param name="source">Nome da conversa, mostrado no editor quando há mais de uma.</param>
    public async Task<AgentPermissionDecision?> ReviewAsync(AgentPermissionRequest request, string filePath, object? owner, string? source, CancellationToken cancellationToken)
    {
        UpdateWaiting(+1);
        try
        {
            await _turn.WaitAsync(cancellationToken);
        }
        finally
        {
            UpdateWaiting(-1);
        }

        try
        {
            return await ShowAsync(request, filePath, owner, source, cancellationToken);
        }
        finally
        {
            _turn.Release();
        }
    }

    private async Task<AgentPermissionDecision?> ShowAsync(AgentPermissionRequest request, string filePath, object? owner, string? source, CancellationToken cancellationToken)
    {
        var path = Path.GetFullPath(filePath);
        var isNewFile = !await Task.Run(() => File.Exists(path), cancellationToken);
        var current = string.Empty;
        if (!isNewFile)
        {
            var content = await EditorFile.ReadAsync(path, cancellationToken);
            if (content.IsFailure)
                return null;

            current = content.Value.Text;
        }

        var diff = await Task.Run(() => AgentEditPreview.Apply(request, current) is { } proposed ? LineDiff.Compute(current, proposed) : null, cancellationToken);
        if (diff is null)
            return null;

        var review = new EditReview(path, diff, isNewFile) { Waiting = _waiting, Source = source };
        var previous = editor.ActiveTab;
        var tab = isNewFile ? editor.OpenProvisional(path) : await editor.OpenAsync(path);
        if (tab is null)
            return null;

        tab.Review = review;
        var shown = _shown = new Shown(request.ToolUseId, owner, tab, review, previous);
        Current = review;
        var decision = AgentPermissionDecision.Allowed;
        try
        {
            decision = await shown.Decision.Task.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            decision = new AgentPermissionDecision.Deny(string.Empty);
            throw;
        }
        finally
        {
            _shown = null;
            Current = null;
            if (decision is AgentPermissionDecision.Deny)
                Withdraw(shown);
            else
                _applying[shown.ToolUseId] = shown;
        }

        return decision;
    }

    public void Accept()
    {
        if (_shown is not { } shown)
            return;

        shown.Review.IsApplying = true;
        shown.Decision.TrySetResult(AgentPermissionDecision.Allowed);
    }

    /// <summary>Recusa, levando ao Claude o comentário de "Pedir ajuste", se houver.</summary>
    public void Reject()
    {
        if (_shown is { } shown)
            shown.Decision.TrySetResult(new AgentPermissionDecision.Deny(DenyReason.For(shown.Review.IsCommenting ? shown.Review.Comment : null)));
    }

    /// <summary>Abre ou fecha a caixa de "Pedir ajuste" da edição atual.</summary>
    public void ToggleComment()
    {
        if (Current is { } review)
            review.IsCommenting = !review.IsCommenting;
    }

    /// <summary>A ferramenta terminou: tira o diff e mostra o arquivo como ficou no disco.</summary>
    public async Task FinishAsync(string toolUseId)
    {
        if (!_applying.Remove(toolUseId, out var shown))
            return;

        if (!shown.Review.IsNewFile)
        {
            await editor.ReconcileWithDiskAsync(shown.Tab);
            shown.Tab.Review = null;
            return;
        }

        var wasActive = editor.ActiveTab == shown.Tab;
        editor.CloseWithoutPrompt(shown.Tab);
        if (await Task.Run(() => File.Exists(shown.Review.FilePath)))
            await editor.OpenAsync(shown.Review.FilePath, activate: wasActive);
        else if (wasActive)
            Restore(shown);
    }

    /// <summary>O turno da conversa acabou: nenhum diff aceito dela pode ficar preso na tela.</summary>
    public async Task FinishAllAsync(object? owner)
    {
        foreach (var (toolUseId, _) in _applying.Where(pair => pair.Value.Owner == owner).ToList())
            await FinishAsync(toolUseId);
    }

    private void Withdraw(Shown shown)
    {
        shown.Tab.Review = null;
        if (!shown.Review.IsNewFile)
            return;

        var wasActive = editor.ActiveTab == shown.Tab;
        editor.CloseWithoutPrompt(shown.Tab);
        if (wasActive)
            Restore(shown);
    }

    private void Restore(Shown shown)
    {
        if (shown.Previous is { } previous && editor.Tabs.Contains(previous))
            editor.ActiveTab = previous;
    }

    private void UpdateWaiting(int change)
    {
        _waiting += change;
        if (Current is { } review)
            review.Waiting = _waiting;
    }

    private sealed record Shown(string ToolUseId, object? Owner, EditorDocumentViewModel Tab, EditReview Review, EditorDocumentViewModel? Previous)
    {
        public TaskCompletionSource<AgentPermissionDecision> Decision { get; } = new();
    }
}

/// <summary>Texto da recusa. O Claude a recebe como erro da ferramenta: precisa ficar claro que é o usuário.</summary>
internal static class DenyReason
{
    public static string For(string? comment) => string.IsNullOrWhiteSpace(comment)
        ? "O usuário recusou esta ação na IDE. Não tente de novo do mesmo jeito; pergunte como prefere seguir."
        : $"O usuário recusou esta ação na IDE e pediu: {comment.Trim()}";
}