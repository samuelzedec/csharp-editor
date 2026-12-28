using System.Text;

using AvaloniaEdit.Document;

using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.App.Features.Explorer;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>
/// Um arquivo aberto numa aba. O <see cref="TextDocument"/> do AvaloniaEdit é a fonte da verdade do
/// texto na UI; cada mudança vira um <see cref="TextChange"/> com posições UTF-16 do texto anterior,
/// entregue em lote quando a edição termina (<see cref="ChangesReady"/>).
/// </summary>
internal sealed partial class EditorDocumentViewModel : WorkspaceTab
{
    private readonly List<TextChange> _pending = [];

    public EditorDocumentViewModel(string filePath, string text, Encoding encoding)
    {
        FilePath = filePath;
        Uri = DocumentUri.FromFilePath(filePath);
        Encoding = encoding;
        Document = new TextDocument(text) { FileName = filePath };
        Document.UndoStack.MarkAsOriginalFile();
        SavedText = text;
        Document.Changing += OnChanging;
        Document.Changed += OnChanged;
        Document.UpdateFinished += (_, _) => FlushChanges();
        Document.UndoStack.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UndoStack.IsOriginalFile))
                IsDirty = !Document.UndoStack.IsOriginalFile;
        };
    }

    public string FilePath { get; }
    public DocumentUri Uri { get; }
    public Encoding Encoding { get; }
    public TextDocument Document { get; }
    public string Title => Path.GetFileName(FilePath);
    public string Icon => FileIcons.For(Title, isDirectory: false, isExpanded: false);
    public string Extension => Path.GetExtension(FilePath).ToLowerInvariant();

    /// <summary>Linguagem para o servidor; <c>null</c> quando o arquivo não é sincronizado (só C# nesta fase).</summary>
    public string? LanguageId => !IsProvisional && Extension is ".cs" or ".csx" ? "csharp" : null;

    /// <summary>Arquivo que ainda não existe: a aba só mostra a revisão de quem quer criá-lo.</summary>
    public bool IsProvisional { get; init; }

    /// <summary>Versão LSP do documento: 1 ao abrir, +1 a cada lote de mudanças.</summary>
    public int Version { get; private set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayTitle))]
    public partial bool IsDirty { get; private set; }

    public string DisplayTitle => IsDirty ? $"{Title} ●" : Title;

    /// <summary>
    /// Aba de prévia, aberta com um clique no explorer: o próximo arquivo aberto assim toma o lugar dela.
    /// Editar o texto, ou abrir o arquivo com dois cliques, fixa a aba.
    /// </summary>
    [ObservableProperty]
    public partial bool IsPreview { get; set; }

    partial void OnIsDirtyChanged(bool value)
    {
        if (value)
            IsPreview = false;
    }

    /// <summary>Posição do cursor (zero-based), atualizada pelo editor.</summary>
    [ObservableProperty]
    public partial TextPosition Caret { get; set; }

    /// <summary>Testes e classes de teste marcados na margem (lentes do Roslyn), com o último resultado.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<Tests.TestMarker> TestMarkers { get; set; } = [];

    /// <summary>O estado de algum marcador mudou, sem a lista mudar: a margem redesenha.</summary>
    public void NotifyTestMarkersChanged() => OnPropertyChanged(nameof(TestMarkers));

    /// <summary>Onde o programa depurado está parado neste arquivo (Fase 1E, E3), ou <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial Debugging.ExecutionPoint? Execution { get; set; }

    /// <summary>Diagnostics atuais do servidor para este arquivo.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrors))]
    public partial IReadOnlyList<Csharp.Editor.Core.Diagnostics.EditorDiagnostic> Diagnostics { get; set; } = [];

    /// <summary>Arquivo com ao menos um erro: o título da aba ganha sublinhado ondulado (avisos não).</summary>
    public bool HasErrors => Diagnostics.Any(diagnostic => diagnostic.Severity == Csharp.Editor.Core.Diagnostics.DiagnosticSeverity.Error);

    /// <summary>Erro ou aviso na linha do cursor: o mais grave e, entre iguais, o mais próximo do cursor.</summary>
    public Csharp.Editor.Core.Diagnostics.EditorDiagnostic? ProblemAtCaret => Diagnostics
        .Where(diagnostic => diagnostic.Severity is Csharp.Editor.Core.Diagnostics.DiagnosticSeverity.Error or Csharp.Editor.Core.Diagnostics.DiagnosticSeverity.Warning)
        .Where(diagnostic => diagnostic.Range.Start.Line <= Caret.Line && diagnostic.Range.End.Line >= Caret.Line)
        .OrderBy(diagnostic => diagnostic.Severity)
        .ThenBy(diagnostic => Math.Abs(diagnostic.Range.Start.Character - Caret.Character))
        .FirstOrDefault();

    /// <summary>Edição do agente em revisão nesta aba; enquanto existe, o editor a mostra no lugar do texto.</summary>
    [ObservableProperty]
    public partial EditReview? Review { get; set; }

    /// <summary>Trecho selecionado no editor (zero-based), ou nulo sem seleção.</summary>
    [ObservableProperty]
    public partial TextRange? Selection { get; set; }

    /// <summary>
    /// Texto novo do disco que não entrou no buffer porque há alterações não salvas: o usuário escolhe.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDiskConflict))]
    public partial string? DiskConflict { get; private set; }

    public bool HasDiskConflict => DiskConflict is not null;

    /// <summary>Indentação efetiva deste arquivo (usuário ou <c>.editorconfig</c>).</summary>
    [ObservableProperty]
    public partial Indentation Indentation { get; set; } = Indentation.FromSettings(Settings.UserSettings.Default);

    /// <summary>Pré-visualização, só em abas Markdown (ligada pelo workspace ao abrir).</summary>
    public Markdown.MarkdownPreviewViewModel? Markdown { get; set; }

    /// <summary>Lote de mudanças pronto com a nova versão.</summary>
    public event Action<EditorDocumentViewModel, int, IReadOnlyList<TextChange>>? ChangesReady;

    /// <summary>Texto como está no disco (do abrir ou do último salvar).</summary>
    public string SavedText { get; private set; } = string.Empty;

    /// <summary>
    /// O arquivo mudou no disco por fora da IDE. Sem alterações pendentes, o buffer acompanha num único
    /// desfazer; com elas, nada é sobrescrito e a aba avisa.
    /// </summary>
    public void ApplyDiskText(string text)
    {
        if (text == SavedText)
            return;

        if (text == Document.Text)
        {
            MarkSaved(text);
            return;
        }

        if (IsDirty)
        {
            DiskConflict = text;
            return;
        }

        ReplaceText(text);
        MarkSaved(text);
    }

    /// <summary>Resolve o conflito com o disco: usa o texto de lá, ou mantém o do editor para salvar por cima.</summary>
    public void ResolveDiskConflict(bool useDisk)
    {
        if (DiskConflict is not { } text)
            return;

        DiskConflict = null;
        if (useDisk)
        {
            ReplaceText(text);
            MarkSaved(text);
        }
        else
        {
            SavedText = text;
        }
    }

    /// <summary>Troca só o trecho do meio que mudou, para o cursor e a rolagem ficarem onde estão.</summary>
    private void ReplaceText(string text)
    {
        var current = Document.Text;
        var shared = Math.Min(current.Length, text.Length);
        var prefix = current.AsSpan().CommonPrefixLength(text);
        if (prefix > 0 && current[prefix - 1] is '\r' or >= '\uD800' and <= '\uDBFF')
            prefix--;

        var suffix = 0;
        while (suffix < shared - prefix && current[^(suffix + 1)] == text[^(suffix + 1)])
            suffix++;

        if (suffix > 0 && current[^suffix] is '\n' or >= '\uDC00' and <= '\uDFFF')
            suffix--;

        Document.Replace(prefix, current.Length - prefix - suffix, text[prefix..^suffix]);
    }

    /// <param name="savedText">O texto que foi gravado (lido antes da gravação, na UI thread).</param>
    public void MarkSaved(string savedText)
    {
        DiskConflict = null;
        Document.UndoStack.MarkAsOriginalFile();
        SavedText = savedText;
    }

    private void OnChanging(object? sender, DocumentChangeEventArgs e)
    {
        var start = ToPosition(e.Offset);
        var end = ToPosition(e.Offset + e.RemovalLength);
        _pending.Add(new TextChange(new TextRange(start, end), e.InsertedText.Text));
    }

    private void OnChanged(object? sender, DocumentChangeEventArgs e)
    {
        if (!Document.IsInUpdate)
            FlushChanges();
    }

    private void FlushChanges()
    {
        if (_pending.Count == 0)
            return;

        Version++;
        var changes = _pending.ToArray();
        _pending.Clear();
        ChangesReady?.Invoke(this, Version, changes);
    }

    private TextPosition ToPosition(int offset)
    {
        var location = Document.GetLocation(offset);
        return new TextPosition(location.Line - 1, location.Column - 1);
    }
}