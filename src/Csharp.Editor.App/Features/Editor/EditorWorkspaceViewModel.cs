using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.App.Features.Settings;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Language;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Lsp.Language;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>Navegação pedida ao editor (abrir arquivo e posicionar o cursor).</summary>
internal sealed record EditorNavigation(EditorDocumentViewModel Document, TextPosition Position);

/// <summary>
/// Abas do editor. Abrir lê o arquivo fora da UI thread; arquivos C# são sincronizados com o servidor
/// pelo <see cref="DocumentSyncFeature"/> (didOpen, didChange incremental, didSave, didClose).
/// </summary>
/// <summary>Resultado de <see cref="EditorWorkspaceViewModel.FormatAsync"/>.</summary>
internal enum FormatOutcome
{
    Formatted,
    Discarded,
    Failed,
    Unsupported,
}

internal sealed partial class EditorWorkspaceViewModel : ObservableObject
{
    private readonly DocumentSyncFeature sync;
    private readonly IDialogService? dialogs;
    private readonly ILogger _logger;
    private readonly LanguageFeatures? _language;
    private readonly SettingsService? _settingsService;
    private readonly Dictionary<DocumentUri, IReadOnlyList<Csharp.Editor.Core.Diagnostics.EditorDiagnostic>> _diagnostics = [];

    public EditorWorkspaceViewModel(
        DocumentSyncFeature sync,
        IDialogService? dialogs = null,
        ILogger<EditorWorkspaceViewModel>? logger = null,
        SettingsService? settings = null,
        LanguageFeatures? language = null,
        Infrastructure.Metrics.MetricsLog? metrics = null)
    {
        Metrics = metrics;
        _language = language;
        this.sync = sync;
        this.dialogs = dialogs;
        _logger = logger ?? NullLogger<EditorWorkspaceViewModel>.Instance;
        _settingsService = settings;
        Settings = settings?.Current ?? UserSettings.Default;
        Tabs.CollectionChanged += OnTabsChanged;
        if (settings is not null)
            settings.Changed += updated => _ = ApplySettingsAsync(updated);
    }

    /// <summary>Ações rápidas e lâmpada; ligado na composição (depende do aplicador, que depende deste workspace).</summary>
    public QuickActionsViewModel? QuickActions { get; set; }

    /// <summary>Rename (<c>Shift+F6</c>); ligado na composição, como <see cref="QuickActions"/>.</summary>
    public RenameViewModel? Rename { get; set; }

    /// <summary>Configurações atuais do editor; a view reage a mudanças nesta propriedade.</summary>
    [ObservableProperty]
    public partial UserSettings Settings { get; private set; }

    /// <summary>Métricas (latência tecla → frame), quando registradas.</summary>
    public Infrastructure.Metrics.MetricsLog? Metrics { get; }

    /// <summary>Ir para definição (comando <c>editor.goToDefinition</c>), ligado pelo shell; parâmetro opcional: posição.</summary>
    public System.Windows.Input.ICommand? GoToDefinition { get; set; }

    /// <summary>Executar os testes de um marcador da margem (comando <c>tests.runMarker</c>), ligado pelo shell.</summary>
    public System.Windows.Input.ICommand? RunTestMarker { get; set; }

    public System.Windows.Input.ICommand? DebugTestMarker { get; set; }

    /// <summary>Breakpoints da solução, para a margem (Fase 1E, E3).</summary>
    public Debugging.BreakpointsViewModel? Breakpoints { get; set; }

    /// <summary>Alterna o breakpoint de uma <see cref="Debugging.BreakpointLocation"/> (clique na margem).</summary>
    public System.Windows.Input.ICommand? ToggleBreakpoint { get; set; }

    /// <summary>Remove um <see cref="Debugging.Breakpoint"/> (menu do breakpoint na margem).</summary>
    public System.Windows.Input.ICommand? RemoveBreakpoint { get; set; }

    /// <summary>Pedido para a view abrir o popup de completion (comando <c>editor.triggerCompletion</c>).</summary>
    public event Action? CompletionRequested;

    public void RequestCompletion() => CompletionRequested?.Invoke();

    /// <summary>Completar de arquivos fora do servidor de linguagem (o console SQL).</summary>
    public IDocumentCompletion? DocumentCompletion { get; set; }

    /// <summary>Antes de fechar um arquivo (o console resolve a transação aberta); falso cancela o fechamento.</summary>
    public Func<EditorDocumentViewModel, Task<bool>>? BeforeClose { get; set; }

    public bool CanComplete(EditorDocumentViewModel document) =>
        document.Review is null && (document.LanguageId is not null || DocumentCompletion?.Handles(document) == true);

    public async Task<Result<CompletionList>> CompletionAsync(EditorDocumentViewModel document, TextPosition position, char? trigger, CancellationToken cancellationToken)
    {
        if (document.LanguageId is null && DocumentCompletion is { } other && other.Handles(document))
        {
            var line = document.Document.GetLineByNumber(Math.Clamp(position.Line + 1, 1, document.Document.LineCount));
            return await other.CompleteAsync(document, line.Offset + Math.Clamp(position.Character, 0, line.Length), trigger is null, cancellationToken);
        }

        return _language is null || document.LanguageId is null
            ? CompletionList.Empty
            : await _language.CompletionAsync(document.Uri, position, trigger, cancellationToken);
    }

    /// <summary>Texto que o servidor insere depois de <c>///</c> ou de Enter num comentário de documentação.</summary>
    public Task<Result<TextEditAtCaret?>> AutoInsertAsync(EditorDocumentViewModel document, TextPosition position, char typed, CancellationToken cancellationToken) =>
        _language is null || document.LanguageId is null
            ? Task.FromResult(Result<TextEditAtCaret?>.Success(null))
            : _language.AutoInsertAsync(document.Uri, position, typed, document.Indentation.InsertSpaces, document.Indentation.InsertSpaces ? document.Indentation.Size : document.Indentation.TabWidth, cancellationToken);

    public Task<Result<CompletionEntry>> ResolveAsync(CompletionEntry entry, CancellationToken cancellationToken) =>
        _language is null ? Task.FromResult(Result<CompletionEntry>.Success(entry)) : _language.ResolveAsync(entry, cancellationToken);

    public Task<Result<HoverInfo?>> HoverAsync(EditorDocumentViewModel document, TextPosition position, CancellationToken cancellationToken) =>
        _language is null || document.LanguageId is null
            ? Task.FromResult(Result<HoverInfo?>.Success(null))
            : _language.HoverAsync(document.Uri, position, cancellationToken);

    /// <summary>
    /// Vai para a definição do símbolo na posição (ou no cursor). Definição em metadata, sem fonte na
    /// solução, só mostra aviso: a decompilação é da Fase 1.
    /// </summary>
    public async Task GoToDefinitionAsync(TextPosition? position = null)
    {
        if (ActiveTab is not { LanguageId: not null } document || _language is null)
            return;

        var result = await _language.DefinitionAsync(document.Uri, position ?? document.Caret, CancellationToken.None);
        if (result.IsFailure)
        {
            Notice = result.Error.Message;
            return;
        }

        if (result.Value is not [var target, ..])
        {
            Notice = "Nenhuma definição encontrada.";
            return;
        }

        if (target.IsMetadata)
        {
            Notice = "Definição em metadata (sem fonte na solução): a decompilação chega na Fase 1E.";
            return;
        }

        if (target.Uri.ToFilePath() is { IsSuccess: true } path)
            await OpenAsync(path.Value, target.Range.Start);
    }

    /// <summary>Guarda os diagnostics de um arquivo e atualiza a aba, se estiver aberta.</summary>
    public void ApplyDiagnostics(DocumentUri uri, IReadOnlyList<Csharp.Editor.Core.Diagnostics.EditorDiagnostic> diagnostics)
    {
        if (diagnostics.Count == 0)
            _diagnostics.Remove(uri);
        else
            _diagnostics[uri] = diagnostics;

        foreach (var tab in Tabs.Where(tab => tab.Uri == uri))
            tab.Diagnostics = diagnostics;
    }

    /// <summary>Aplica configurações novas e recalcula a indentação efetiva de cada aba aberta.</summary>
    public async Task ApplySettingsAsync(UserSettings settings)
    {
        Settings = settings;
        foreach (var tab in Tabs.ToList())
            tab.Indentation = await Indentation.ResolveAsync(tab.FilePath, settings, CancellationToken.None);
    }

    /// <summary>Abas de arquivo. A faixa de abas mostra <see cref="Items"/>, que tem também as abas sem texto.</summary>
    public ObservableCollection<EditorDocumentViewModel> Tabs { get; } = [];

    /// <summary>Todas as abas, na ordem da faixa: os arquivos de <see cref="Tabs"/> e as abas sem texto (ADR-0022).</summary>
    public ObservableCollection<WorkspaceTab> Items { get; } = [];

    /// <summary>Botão de fechar da aba (comando <c>editor.closeTab</c>), ligado pelo shell.</summary>
    public System.Windows.Input.ICommand? CloseTab { get; set; }

    /// <summary>Decisões da edição em revisão (comandos <c>claude.*</c>), ligadas pelo shell.</summary>
    public System.Windows.Input.ICommand? AcceptReview { get; set; }
    public System.Windows.Input.ICommand? RejectReview { get; set; }
    public System.Windows.Input.ICommand? CommentReview { get; set; }

    /// <summary>"Corrigir com Claude", com o diagnostic como parâmetro.</summary>
    public System.Windows.Input.ICommand? FixProblem { get; set; }

    /// <summary>Comandos de outras features para o cursor, somados ao menu de ações rápidas (ADR-0022).</summary>
    public Func<EditorDocumentViewModel, Task<IReadOnlyList<QuickCommand>>>? QuickCommands { get; set; }

    /// <summary>Conflito com o disco: fica com o texto de lá, ou com o do editor.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void ResolveConflict(bool useDisk) => ActiveTab?.ResolveDiskConflict(useDisk);

    /// <summary>A aba de arquivo ativa; nula quando a ativa é uma aba sem texto. Comandos de texto olham só para ela.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTextTab))]
    public partial EditorDocumentViewModel? ActiveTab { get; set; }

    /// <summary>A aba selecionada na faixa, de qualquer tipo.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTabs), nameof(ActiveOther))]
    public partial WorkspaceTab? ActiveItem { get; set; }

    public bool HasTabs => ActiveItem is not null;

    public bool HasTextTab => ActiveTab is not null;

    /// <summary>A aba ativa quando não é de arquivo: o conteúdo dela vem do <c>DataTemplate</c> do tipo.</summary>
    public WorkspaceTab? ActiveOther => ActiveItem is EditorDocumentViewModel ? null : ActiveItem;

    partial void OnActiveTabChanged(EditorDocumentViewModel? value)
    {
        if (value is not null)
            ActiveItem = value;
        else if (ActiveItem is EditorDocumentViewModel)
            ActiveItem = Items.LastOrDefault(item => item is not EditorDocumentViewModel);
    }

    partial void OnActiveItemChanged(WorkspaceTab? value)
    {
        if (value is EditorDocumentViewModel document)
            ActiveTab = document;
        else if (value is not null)
            ActiveTab = null;
        else if (ActiveTab is not null && Tabs.Count == 0)
            ActiveTab = null;
    }

    /// <summary>Abre uma aba sem texto, ou ativa a que já existe com a mesma chave.</summary>
    public T Show<T>(T tab, Func<T, bool>? same = null)
        where T : WorkspaceTab
    {
        if (same is not null && Items.OfType<T>().FirstOrDefault(same) is { } existing)
        {
            ActiveItem = existing;
            return existing;
        }

        var index = ActiveItem is null ? -1 : Items.IndexOf(ActiveItem);
        Items.Insert(index < 0 ? Items.Count : index + 1, tab);
        ActiveItem = tab;
        return tab;
    }

    /// <summary>Fecha qualquer aba: as de arquivo passam pelo <see cref="CloseAsync"/>, que pergunta se salva.</summary>
    public async Task<bool> CloseItemAsync(WorkspaceTab? tab = null)
    {
        tab ??= ActiveItem;
        if (tab is null)
            return false;

        if (tab is EditorDocumentViewModel document)
            return await CloseAsync(document);

        var index = Items.IndexOf(tab);
        if (index < 0)
            return false;

        Items.RemoveAt(index);
        tab.Closed();
        if (ActiveItem == tab)
            ActiveItem = Items.Count == 0 ? null : Items[Math.Min(index, Items.Count - 1)];

        return true;
    }

    /// <summary>Mantém <see cref="Items"/> com os arquivos de <see cref="Tabs"/> na mesma ordem relativa.</summary>
    private void OnTabsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case System.Collections.Specialized.NotifyCollectionChangedAction.Add:
                foreach (EditorDocumentViewModel added in e.NewItems!)
                {
                    var position = Tabs.IndexOf(added);
                    var next = position + 1 < Tabs.Count ? Items.IndexOf(Tabs[position + 1]) : -1;
                    if (next >= 0)
                        Items.Insert(next, added);
                    else
                        Items.Add(added);
                }

                break;
            case System.Collections.Specialized.NotifyCollectionChangedAction.Remove:
                foreach (EditorDocumentViewModel removed in e.OldItems!)
                    Items.Remove(removed);
                break;
            case System.Collections.Specialized.NotifyCollectionChangedAction.Replace:
                for (var index = 0; index < e.OldItems!.Count; index++)
                {
                    var at = Items.IndexOf((WorkspaceTab)e.OldItems[index]!);
                    if (at >= 0)
                        Items[at] = (WorkspaceTab)e.NewItems![index]!;
                }

                break;
            default:
                foreach (var stale in Items.OfType<EditorDocumentViewModel>().Where(item => !Tabs.Contains(item)).ToList())
                    Items.Remove(stale);
                foreach (var missing in Tabs.Where(tab => !Items.Contains(tab)))
                    Items.Add(missing);
                break;
        }
    }

    [ObservableProperty]
    public partial string? Notice { get; set; }

    /// <summary>Pedido para a view posicionar o cursor (abrir na linha de um problema, por exemplo).</summary>
    public event Action<EditorNavigation>? NavigationRequested;

    /// <param name="preview">
    /// Abre como aba de prévia (<see cref="EditorDocumentViewModel.IsPreview"/>), no lugar da prévia anterior.
    /// Sem prévia, uma aba de prévia já aberta para o arquivo vira aba fixa.
    /// </param>
    /// <summary>Símbolos da solução pelo <c>workspace/symbol</c> (lista vazia sem servidor de linguagem).</summary>
    public Task<Result<IReadOnlyList<SymbolMatch>>> SymbolsAsync(string query, CancellationToken cancellationToken) =>
        _language?.SymbolsAsync(query, cancellationToken) ?? Task.FromResult(Result<IReadOnlyList<SymbolMatch>>.Success([]));

    public async Task<EditorDocumentViewModel?> OpenAsync(string filePath, TextPosition? position = null, bool activate = true, bool preview = false)
    {
        var path = Path.GetFullPath(filePath);
        var document = Tabs.FirstOrDefault(tab => string.Equals(tab.FilePath, path, StringComparison.OrdinalIgnoreCase));
        if (document is not null && !preview)
            document.IsPreview = false;

        if (document is null)
        {
            var content = await EditorFile.ReadAsync(path, CancellationToken.None);
            if (content.IsFailure)
            {
                Notice = content.Error.Message;
                LogOpenFailed(_logger, path, content.Error.Message);
                return null;
            }

            var indentation = await Indentation.ResolveAsync(path, Settings, CancellationToken.None);
            document = Tabs.FirstOrDefault(tab => string.Equals(tab.FilePath, path, StringComparison.OrdinalIgnoreCase));
            if (document is null)
            {
                document = new EditorDocumentViewModel(path, content.Value.Text, content.Value.Encoding) { Indentation = indentation, IsPreview = preview };
                document.Diagnostics = _diagnostics.GetValueOrDefault(document.Uri) ?? [];
                document.ChangesReady += OnChangesReady;
                AttachMarkdown(document, Settings.MarkdownMode);
                var replaced = preview ? Tabs.FirstOrDefault(tab => tab.IsPreview && !tab.IsDirty && tab.Review is null) : null;
                if (replaced is null)
                {
                    Tabs.Add(document);
                }
                else
                {
                    Tabs.Insert(Tabs.IndexOf(replaced), document);
                    CloseWithoutPrompt(replaced);
                }

                if (document.LanguageId is { } languageId)
                    sync.Open(document.Uri, languageId, document.Document.Text);
            }
        }

        Notice = null;
        if (activate || ActiveTab is null)
            ActiveTab = document;

        if (position is { } target)
            NavigationRequested?.Invoke(new EditorNavigation(document, target));

        return document;
    }

    /// <summary>Aba de um arquivo que ainda não existe, só para mostrar a revisão de quem quer criá-lo.</summary>
    public EditorDocumentViewModel OpenProvisional(string filePath)
    {
        var document = new EditorDocumentViewModel(filePath, string.Empty, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { IsProvisional = true };
        Tabs.Add(document);
        Notice = null;
        ActiveTab = document;
        return document;
    }

    /// <summary>
    /// Compara as abas com o disco e traz o que mudou por fora (o agente, um hook, um comando). Alteração
    /// não salva nunca é sobrescrita: a aba fica com o aviso de conflito.
    /// </summary>
    public async Task ReconcileWithDiskAsync(EditorDocumentViewModel? only = null)
    {
        foreach (var document in only is null ? Tabs.ToList() : [only])
        {
            if (document.IsProvisional)
                continue;

            var saved = document.SavedText;
            var content = await EditorFile.ReadAsync(document.FilePath, CancellationToken.None);
            if (content.IsFailure || document.SavedText != saved || !Tabs.Contains(document))
                continue;

            document.ApplyDiskText(content.Value.Text);
            if (!document.IsDirty && document.LanguageId is not null && content.Value.Text != saved)
                sync.Save(document.Uri);
        }
    }

    /// <summary>Salva todas as abas com alterações; para no primeiro erro (o aviso já fica em <see cref="Notice"/>).</summary>
    public async Task<bool> SaveAllAsync()
    {
        foreach (var document in Tabs.Where(tab => tab.IsDirty).ToList())
        {
            if (!await SaveAsync(document))
                return false;
        }

        return true;
    }

    /// <summary>Comenta ou descomenta as linhas da seleção na aba ativa, se o formato tiver comentário de linha.</summary>
    public bool ToggleComment(Infrastructure.EditorSelection selection)
    {
        if (ActiveTab is not { } tab || !ReferenceEquals(tab.Document, selection.Document) || CommentSyntax.ForExtension(tab.Extension) is not { } syntax)
            return false;

        LineComment.Toggle(tab.Document, selection.Start, selection.Length, syntax);
        return true;
    }

    /// <summary>Espera máxima pela formatação ao salvar; passou disso, salva sem formatar.</summary>
    public TimeSpan FormatOnSaveTimeout { get; set; } = TimeSpan.FromMilliseconds(1500);

    /// <summary>
    /// Formata a aba pelo servidor (o Roslyn aplica o <c>.editorconfig</c>): o documento inteiro ou só
    /// <paramref name="range"/>. As edições entram num único desfazer. Se o texto mudar antes da
    /// resposta, o request é cancelado e o resultado descartado.
    /// </summary>
    public async Task<FormatOutcome> FormatAsync(EditorDocumentViewModel? document = null, TextRange? range = null, CancellationToken cancellationToken = default)
    {
        document ??= ActiveTab;
        if (document?.LanguageId is null || document.Review is not null || _language is null)
            return FormatOutcome.Unsupported;

        var version = document.Version;
        using var stale = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        void OnChanged(EditorDocumentViewModel _, int __, IReadOnlyList<TextChange> ___) => stale.Cancel();
        document.ChangesReady += OnChanged;
        Result<IReadOnlyList<TextChange>> edits;
        try
        {
            edits = await _language.FormatAsync(document.Uri, range, document.Indentation.Size, document.Indentation.InsertSpaces, stale.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return FormatOutcome.Discarded;
        }
        finally
        {
            document.ChangesReady -= OnChanged;
        }

        if (edits.IsFailure)
        {
            Notice = $"Não foi possível formatar {document.Title}: {edits.Error.Message}";
            return FormatOutcome.Failed;
        }

        if (document.Version != version)
            return FormatOutcome.Discarded;

        if (edits.Value!.Count == 0)
            return FormatOutcome.Formatted;

        document.Document.BeginUpdate();
        try
        {
            var applied = BufferEdits.Apply(document.Document, edits.Value);
            if (applied.IsFailure)
            {
                Notice = $"Não foi possível formatar {document.Title}: {applied.Error.Message}";
                return FormatOutcome.Failed;
            }
        }
        finally
        {
            document.Document.EndUpdate();
        }

        return FormatOutcome.Formatted;
    }

    public async Task<bool> SaveAsync(EditorDocumentViewModel? document = null)
    {
        document ??= ActiveTab;
        if (document is null)
            return false;

        if (Settings.FormatOnSave && document.LanguageId is not null && _language is { IsAvailable: true })
        {
            using var timeout = new CancellationTokenSource(FormatOnSaveTimeout);
            try
            {
                await FormatAsync(document, cancellationToken: timeout.Token);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                Notice = $"{document.Title} foi salvo sem formatar: o servidor não respondeu a tempo.";
            }
        }

        var text = document.Document.Text;
        try
        {
            await EditorFile.WriteAsync(document.FilePath, text, document.Encoding, CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Notice = $"Não foi possível salvar {document.Title}: {exception.Message}";
            LogSaveFailed(_logger, document.FilePath, exception);
            return false;
        }

        document.MarkSaved(text);
        if (document.LanguageId is not null)
            sync.Save(document.Uri);

        return true;
    }

    /// <summary>Fecha a aba; com alterações não salvas, pergunta se salva, descarta ou cancela.</summary>
    public async Task<bool> CloseAsync(EditorDocumentViewModel? document = null)
    {
        document ??= ActiveTab;
        if (document is null)
            return false;

        if (BeforeClose is { } beforeClose && !await beforeClose(document))
            return false;

        if (document.IsDirty && dialogs is not null)
        {
            var choice = await dialogs.AskSaveChangesAsync($"Salvar as alterações em {document.Title}?");
            if (choice == SaveChoice.Cancel || (choice == SaveChoice.Save && !await SaveAsync(document)))
                return false;
        }

        var index = Tabs.IndexOf(document);
        Tabs.Remove(document);
        document.ChangesReady -= OnChangesReady;
        DetachMarkdown(document);
        if (document.LanguageId is not null)
            sync.Close(document.Uri);

        if (ActiveTab == document)
            ActiveTab = Tabs.Count == 0 ? null : Tabs[Math.Min(index, Tabs.Count - 1)];

        return true;
    }

    /// <summary>Antes de fechar a solução ou a janela: pergunta uma vez sobre todos os arquivos não salvos.</summary>
    public async Task<bool> ConfirmCloseAllAsync()
    {
        var dirty = Tabs.Where(tab => tab.IsDirty).ToList();
        if (dirty.Count > 0 && dialogs is not null)
        {
            var choice = await dialogs.AskSaveChangesAsync(dirty.Count == 1
                ? $"Salvar as alterações em {dirty[0].Title}?"
                : $"Salvar as alterações em {dirty.Count} arquivos?");
            if (choice == SaveChoice.Cancel)
                return false;

            if (choice == SaveChoice.Save)
            {
                foreach (var document in dirty)
                {
                    if (!await SaveAsync(document))
                        return false;
                }
            }
        }

        foreach (var document in Tabs.ToList())
        {
            document.ChangesReady -= OnChangesReady;
            DetachMarkdown(document);
            if (document.LanguageId is not null)
                sync.Close(document.Uri);
        }

        Tabs.Clear();
        foreach (var other in Items.ToList())
        {
            Items.Remove(other);
            other.Closed();
        }

        ActiveTab = null;
        ActiveItem = null;
        return true;
    }

    /// <summary>
    /// O arquivo da aba foi renomeado no disco (edição do servidor): troca a aba por uma no novo caminho,
    /// na mesma posição, mantendo o texto do buffer (e as alterações não salvas).
    /// </summary>
    public EditorDocumentViewModel MoveTab(EditorDocumentViewModel document, string newPath)
    {
        var index = Tabs.IndexOf(document);
        if (index < 0)
            return document;

        var wasActive = ActiveTab == document;
        var text = document.Document.Text;
        var moved = new EditorDocumentViewModel(Path.GetFullPath(newPath), document.IsDirty ? document.SavedText : text, document.Encoding)
        {
            Indentation = document.Indentation,
        };
        if (document.IsDirty)
            moved.Document.Text = text;

        document.ChangesReady -= OnChangesReady;
        if (document.LanguageId is not null)
            sync.Close(document.Uri);

        moved.Diagnostics = _diagnostics.GetValueOrDefault(moved.Uri) ?? [];
        moved.ChangesReady += OnChangesReady;
        DetachMarkdown(document);
        AttachMarkdown(moved, document.Markdown?.Mode ?? Settings.MarkdownMode);
        Tabs[index] = moved;
        if (moved.LanguageId is { } languageId)
            sync.Open(moved.Uri, languageId, moved.Document.Text);

        if (wasActive)
            ActiveTab = moved;

        return moved;
    }

    /// <summary>Fecha a aba sem perguntar (o arquivo foi apagado por uma edição do servidor).</summary>
    public void CloseWithoutPrompt(EditorDocumentViewModel document)
    {
        var index = Tabs.IndexOf(document);
        if (index < 0)
            return;

        Tabs.RemoveAt(index);
        document.ChangesReady -= OnChangesReady;
        DetachMarkdown(document);
        if (document.LanguageId is not null)
            sync.Close(document.Uri);

        if (ActiveTab == document)
            ActiveTab = Tabs.Count == 0 ? null : Tabs[Math.Min(index, Tabs.Count - 1)];
    }

    /// <summary>Comando dos botões de modo da aba Markdown (parâmetro <see cref="Markdown.MarkdownMode"/>).</summary>
    public System.Windows.Input.ICommand? SetMarkdownMode { get; set; }

    /// <summary>Muda o modo da aba Markdown ativa e lembra a escolha para as próximas abas.</summary>
    public void ChangeMarkdownMode(Markdown.MarkdownMode mode)
    {
        if (ActiveTab?.Markdown is not { } preview)
            return;

        preview.Mode = mode;
        if (_settingsService is not null)
            _ = _settingsService.UpdateAsync(current => current with { MarkdownMode = mode }, CancellationToken.None);
    }

    /// <summary><c>markdown.togglePreview</c>: Editor → Dividido → Pré-visualização → Editor.</summary>
    public void CycleMarkdownMode()
    {
        if (ActiveTab?.Markdown is { } preview)
            ChangeMarkdownMode(preview.Next());
    }

    private static void AttachMarkdown(EditorDocumentViewModel document, Markdown.MarkdownMode mode)
    {
        if (Markdown.MarkdownPreviewViewModel.Supports(document.Extension))
            document.Markdown = new Markdown.MarkdownPreviewViewModel(document, mode);
    }

    private static void DetachMarkdown(EditorDocumentViewModel document)
    {
        document.Markdown?.Detach();
        document.Markdown = null;
    }

    private void OnChangesReady(EditorDocumentViewModel document, int version, IReadOnlyList<TextChange> changes)
    {
        if (document.LanguageId is not null)
            sync.Change(document.Uri, version, changes);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Não foi possível abrir {Path}: {Reason}")]
    private static partial void LogOpenFailed(ILogger logger, string path, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Não foi possível salvar {Path}")]
    private static partial void LogSaveFailed(ILogger logger, string path, Exception exception);
}