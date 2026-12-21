using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.Core.Language;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Lsp.Language;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>Rename em andamento: a caixa de edição fica sobre <see cref="Target"/> até confirmar ou cancelar.</summary>
internal sealed partial class RenameSession(EditorDocumentViewModel document, int version, TextPosition position, RenameTarget target) : ObservableObject
{
    public EditorDocumentViewModel Document { get; } = document;
    public int Version { get; } = version;
    public TextPosition Position { get; } = position;
    public RenameTarget Target { get; } = target;

    [ObservableProperty]
    public partial string NewName { get; set; } = target.Placeholder;
}

/// <summary>
/// Rename (<c>Shift+F6</c>): <c>prepareRename</c> diz se o símbolo pode ser renomeado e onde está o nome;
/// confirmar pede <c>textDocument/rename</c> e aplica pelo <see cref="WorkspaceEditApplier"/> (abas no
/// buffer, fechados em disco). Se o documento mudar com a caixa aberta, o rename é cancelado.
/// </summary>
internal sealed partial class RenameViewModel(EditorWorkspaceViewModel workspace, WorkspaceEditApplier applier, LanguageFeatures? language = null) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive))]
    public partial RenameSession? Session { get; private set; }

    public bool IsActive => Session is not null;

    public async Task<RenameSession?> StartAsync(CancellationToken cancellationToken = default)
    {
        if (workspace.ActiveTab is not { LanguageId: not null } document || language is null)
            return null;

        Cancel();
        var version = document.Version;
        var position = document.Caret;
        var target = await language.PrepareRenameAsync(document.Uri, position, new DocumentText(document.Document.Text), cancellationToken);
        if (document.Version != version || !ReferenceEquals(document, workspace.ActiveTab))
            return null;

        if (target.IsFailure)
        {
            workspace.Notice = target.Error.Message;
            return null;
        }

        var session = new RenameSession(document, version, position, target.Value!);
        document.ChangesReady += OnDocumentChanged;
        workspace.Notice = null;
        Session = session;
        return session;
    }

    /// <summary>Renomeia com o nome digitado. Nome vazio ou igual ao atual só fecha a caixa.</summary>
    public async Task<bool> ConfirmAsync(CancellationToken cancellationToken = default)
    {
        if (Session is not { } session || language is null)
            return false;

        Close(session);
        var name = session.NewName.Trim();
        if (name.Length == 0 || name == session.Target.Placeholder || session.Document.Version != session.Version)
            return false;

        var change = await language.RenameAsync(session.Document.Uri, session.Position, name, cancellationToken);
        if (change.IsFailure)
        {
            workspace.Notice = change.Error.Message;
            return false;
        }

        if (session.Document.Version != session.Version)
            return false;

        var applied = await applier.ApplyAsync(change.Value!, cancellationToken);
        if (applied.IsFailure)
        {
            workspace.Notice = $"Não foi possível renomear para {name}: {applied.Error.Message}";
            return false;
        }

        return true;
    }

    public void Cancel()
    {
        if (Session is { } session)
            Close(session);
    }

    private void Close(RenameSession session)
    {
        session.Document.ChangesReady -= OnDocumentChanged;
        if (ReferenceEquals(Session, session))
            Session = null;
    }

    private void OnDocumentChanged(EditorDocumentViewModel document, int version, IReadOnlyList<TextChange> changes) => Cancel();
}