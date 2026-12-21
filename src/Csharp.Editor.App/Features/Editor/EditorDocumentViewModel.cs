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
internal sealed partial class EditorDocumentViewModel : ObservableObject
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
    public string? LanguageId => Extension is ".cs" or ".csx" ? "csharp" : null;

    /// <summary>Versão LSP do documento: 1 ao abrir, +1 a cada lote de mudanças.</summary>
    public int Version { get; private set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayTitle))]
    public partial bool IsDirty { get; private set; }

    public string DisplayTitle => IsDirty ? $"{Title} ●" : Title;

    /// <summary>Posição do cursor (zero-based), atualizada pelo editor.</summary>
    [ObservableProperty]
    public partial TextPosition Caret { get; set; }

    /// <summary>Diagnostics atuais do servidor para este arquivo.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrors))]
    public partial IReadOnlyList<Csharp.Editor.Core.Diagnostics.EditorDiagnostic> Diagnostics { get; set; } = [];

    /// <summary>Arquivo com ao menos um erro: o título da aba ganha sublinhado ondulado (avisos não).</summary>
    public bool HasErrors => Diagnostics.Any(diagnostic => diagnostic.Severity == Csharp.Editor.Core.Diagnostics.DiagnosticSeverity.Error);

    /// <summary>Indentação efetiva deste arquivo (usuário ou <c>.editorconfig</c>).</summary>
    [ObservableProperty]
    public partial Indentation Indentation { get; set; } = Indentation.FromSettings(Settings.UserSettings.Default);

    /// <summary>Pré-visualização, só em abas Markdown (ligada pelo workspace ao abrir).</summary>
    public Markdown.MarkdownPreviewViewModel? Markdown { get; set; }

    /// <summary>Lote de mudanças pronto com a nova versão.</summary>
    public event Action<EditorDocumentViewModel, int, IReadOnlyList<TextChange>>? ChangesReady;

    /// <summary>Texto como está no disco (do abrir ou do último salvar).</summary>
    public string SavedText { get; private set; } = string.Empty;

    /// <param name="savedText">O texto que foi gravado (lido antes da gravação, na UI thread).</param>
    public void MarkSaved(string savedText)
    {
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