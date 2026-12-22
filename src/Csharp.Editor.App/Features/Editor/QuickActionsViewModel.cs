using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Language;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Lsp.Language;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>
/// Menu de ações rápidas pedido para uma versão do documento; vale só enquanto o texto não mudar.
/// <paramref name="Problem"/> é o problema da linha que dá para mandar ao Claude.
/// </summary>
internal sealed record QuickActionsMenu(EditorDocumentViewModel Document, int Version, IReadOnlyList<CodeActionEntry> Actions, EditorDiagnostic? Problem = null)
{
    /// <summary>Comandos de outras features para o ponto do cursor (abrir a tabela do SQL), depois das ações do servidor.</summary>
    public IReadOnlyList<QuickCommand> Commands { get; init; } = [];
}

/// <summary>Um comando registrado oferecido no menu de ações rápidas.</summary>
internal sealed record QuickCommand(string Title, System.Windows.Input.ICommand Command);

/// <summary>
/// Ações rápidas (<c>Alt+Enter</c>) e a lâmpada da margem. A lâmpada consulta o servidor com debounce
/// quando o cursor para numa linha; mudar de linha ou digitar apaga a lâmpada e cancela o pedido.
/// Escolher uma ação resolve a edição (<c>codeAction/resolve</c>) e aplica pelo <see cref="WorkspaceEditApplier"/>.
/// </summary>
internal sealed partial class QuickActionsViewModel : ObservableObject
{
    private readonly EditorWorkspaceViewModel _workspace;
    private readonly LanguageFeatures? _language;
    private readonly WorkspaceEditApplier _applier;
    private EditorDocumentViewModel? _watched;
    private CancellationTokenSource? _lightbulbRequest;

    public QuickActionsViewModel(EditorWorkspaceViewModel workspace, WorkspaceEditApplier applier, LanguageFeatures? language = null)
    {
        (_workspace, _applier, _language) = (workspace, applier, language);
        workspace.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditorWorkspaceViewModel.ActiveTab))
                Watch(workspace.ActiveTab);
        };
        Watch(workspace.ActiveTab);
    }

    /// <summary>Espera do cursor parado antes de perguntar se há ações na linha.</summary>
    public TimeSpan LightbulbDelay { get; set; } = TimeSpan.FromMilliseconds(300);

    /// <summary>Linha (0-based) da lâmpada na aba ativa; nulo = sem lâmpada.</summary>
    [ObservableProperty]
    public partial int? LightbulbLine { get; private set; }

    /// <summary>Há correção para um erro da linha (lâmpada vermelha); senão, só refatorações (amarela).</summary>
    [ObservableProperty]
    public partial bool LightbulbIsFix { get; private set; }

    /// <summary>Última consulta da lâmpada (os testes aguardam por ela).</summary>
    public Task LightbulbRefresh { get; private set; } = Task.CompletedTask;

    /// <summary>Pedido para a view abrir o menu no cursor.</summary>
    public event Action<QuickActionsMenu>? MenuRequested;

    /// <summary>Ações na posição do cursor da aba ativa; abre o menu ou avisa que não há nenhuma.</summary>
    public async Task<QuickActionsMenu?> RequestAsync(CancellationToken cancellationToken = default)
    {
        if (_workspace.ActiveTab is not { LanguageId: not null } document || _language is null)
            return null;

        var version = document.Version;
        var actions = await FetchAsync(document, document.Caret, cancellationToken);
        if (document.Version != version || !ReferenceEquals(document, _workspace.ActiveTab))
            return null;

        var problem = document.ProblemAtCaret is { } found && _workspace.FixProblem?.CanExecute(found) == true ? found : null;
        var commands = _workspace.QuickCommands is { } source ? await source(document) : [];
        if (document.Version != version || !ReferenceEquals(document, _workspace.ActiveTab))
            return null;

        if (actions.Count == 0 && problem is null && commands.Count == 0)
        {
            _workspace.Notice = "Nenhuma ação rápida disponível aqui.";
            return null;
        }

        var menu = new QuickActionsMenu(document, version, actions, problem) { Commands = commands };
        MenuRequested?.Invoke(menu);
        return menu;
    }

    /// <summary>Manda ao Claude o problema da linha em que o menu abriu.</summary>
    public void FixProblem(QuickActionsMenu menu) => _workspace.FixProblem?.Execute(menu.Problem);

    /// <summary>Aplica a ação escolhida; se o texto mudou desde que o menu abriu, descarta.</summary>
    public async Task<bool> ApplyAsync(QuickActionsMenu menu, CodeActionEntry action, CancellationToken cancellationToken = default)
    {
        if (_language is null || !action.IsEnabled || action.IsGroup || menu.Document.Version != menu.Version)
            return false;

        var change = await _language.ResolveCodeActionAsync(action, cancellationToken);
        if (menu.Document.Version != menu.Version)
            return false;

        if (change.IsFailure)
        {
            _workspace.Notice = change.Error.Message;
            return false;
        }

        var applied = await _applier.ApplyAsync(change.Value!, cancellationToken);
        if (applied.IsFailure)
        {
            _workspace.Notice = $"Não foi possível aplicar \"{action.Title}\": {applied.Error.Message}";
            return false;
        }

        _workspace.Notice = null;
        return true;
    }

    private async Task<IReadOnlyList<CodeActionEntry>> FetchAsync(EditorDocumentViewModel document, TextPosition caret, CancellationToken cancellationToken)
    {
        var line = DiagnosticsOn(document, caret.Line);
        var result = await _language!.CodeActionsAsync(document.Uri, new TextRange(caret, caret), line, cancellationToken);
        return result.IsSuccess ? result.Value! : [];
    }

    private static IReadOnlyList<EditorDiagnostic> DiagnosticsOn(EditorDocumentViewModel document, int line) =>
        [.. document.Diagnostics.Where(diagnostic => diagnostic.Range.Start.Line <= line && diagnostic.Range.End.Line >= line)];

    private void Watch(EditorDocumentViewModel? document)
    {
        if (_watched is not null)
        {
            _watched.PropertyChanged -= OnDocumentPropertyChanged;
            _watched.ChangesReady -= OnDocumentChanged;
        }

        _watched = document;
        ClearLightbulb();
        if (document is null)
            return;

        document.PropertyChanged += OnDocumentPropertyChanged;
        document.ChangesReady += OnDocumentChanged;
        ScheduleLightbulb();
    }

    private void OnDocumentPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorDocumentViewModel.Caret) && _watched is { } document && document.Caret.Line != LightbulbLine)
        {
            ClearLightbulb();
            ScheduleLightbulb();
        }
        else if (e.PropertyName == nameof(EditorDocumentViewModel.Diagnostics))
        {
            ScheduleLightbulb();
        }
    }

    private void OnDocumentChanged(EditorDocumentViewModel document, int version, IReadOnlyList<TextChange> changes)
    {
        ClearLightbulb();
        ScheduleLightbulb();
    }

    private void ClearLightbulb()
    {
        _lightbulbRequest?.Cancel();
        LightbulbLine = null;
        LightbulbIsFix = false;
    }

    private void ScheduleLightbulb()
    {
        _lightbulbRequest?.Cancel();
        if (_watched is not { LanguageId: not null } document || _language is null)
            return;

        var request = _lightbulbRequest = new CancellationTokenSource();
        LightbulbRefresh = RefreshLightbulbAsync(document, request.Token);
    }

    private async Task RefreshLightbulbAsync(EditorDocumentViewModel document, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(LightbulbDelay, cancellationToken);
            var caret = document.Caret;
            var version = document.Version;
            var actions = await FetchAsync(document, caret, cancellationToken);
            if (cancellationToken.IsCancellationRequested || document.Version != version || document.Caret.Line != caret.Line || !ReferenceEquals(document, _watched))
                return;

            var enabled = actions.Any(action => action.IsEnabled);
            LightbulbLine = enabled ? caret.Line : null;
            LightbulbIsFix = enabled
                && actions.Any(action => action.Category == CodeActionCategory.QuickFix)
                && DiagnosticsOn(document, caret.Line).Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        }
        catch (OperationCanceledException)
        {
        }
    }
}