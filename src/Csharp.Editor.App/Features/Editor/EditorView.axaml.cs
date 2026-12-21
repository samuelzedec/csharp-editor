using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

using AvaloniaEdit.TextMate;

using Csharp.Editor.App.Features.Settings;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>
/// Um único <c>TextEditor</c> para todas as abas: trocar de aba troca o <c>TextDocument</c> e a
/// gramática TextMate (realce léxico local, sem depender do servidor).
/// </summary>
internal sealed partial class EditorView : UserControl
{
    private static readonly EditorTheme CodeTheme = new();
    private readonly TextMate.Installation _textMate;
    private readonly SelectionWhitespaceRenderer _selectionWhitespace;
    private readonly DiagnosticsRenderer _diagnostics = new();
    private EditorWorkspaceViewModel? _viewModel;
    private EditorDocumentViewModel? _shownDocument;

    public EditorView()
    {
        InitializeComponent();
        _textMate = Editor.InstallTextMate(CodeTheme);
        _selectionWhitespace = new SelectionWhitespaceRenderer(Editor.TextArea);
        Editor.TextArea.TextView.BackgroundRenderers.Add(_selectionWhitespace);
        Editor.TextArea.TextView.BackgroundRenderers.Add(_diagnostics);
        Editor.TextArea.TextView.PointerHover += OnPointerHover;
        Editor.TextArea.TextView.PointerHoverStopped += (_, _) => ToolTip.SetIsOpen(Editor, false);
        Editor.TextArea.SelectionChanged += (_, _) =>
        {
            if (_selectionWhitespace.IsEnabled)
                Editor.TextArea.TextView.InvalidateLayer(_selectionWhitespace.Layer);
        };
        ApplyThemeColors();
        InstallIndentBackspace();
        Editor.TextArea.Caret.PositionChanged += (_, _) => PushCaret();
        DataContextChanged += (_, _) => Attach(DataContext as EditorWorkspaceViewModel);
    }

    /// <summary>Fundo, texto, seleção, cursor e números de linha vêm das cores do próprio tema.</summary>
    private void ApplyThemeColors()
    {
        Editor.Background = CodeTheme.Brush("editor.background") ?? Editor.Background;
        Editor.Foreground = CodeTheme.Brush("editor.foreground") ?? Editor.Foreground;
        Editor.LineNumbersForeground = CodeTheme.Brush("editorLineNumber.foreground") ?? Editor.LineNumbersForeground;
        Editor.TextArea.SelectionBrush = CodeTheme.Brush("editor.selectionBackground") ?? Editor.TextArea.SelectionBrush;
        Editor.TextArea.CaretBrush = CodeTheme.Brush("editorCursor.foreground") ?? Editor.TextArea.CaretBrush;
        Editor.TextArea.TextView.CurrentLineBackground = CodeTheme.Brush("editor.lineHighlightBackground");
        Editor.TextArea.TextView.CurrentLineBorder = new Pen(Brushes.Transparent);
        Editor.Options.HighlightCurrentLine = true;
        if (Editor.TextArea.LeftMargins is [var lineNumbers, ..])
            lineNumbers.Margin = new Avalonia.Thickness(8, 0, 12, 0);

        var whitespace = CodeTheme.Brush("editorWhitespace.foreground") ?? Brushes.Gray;
        Editor.TextArea.TextView.NonPrintableCharacterBrush = whitespace;
        _selectionWhitespace.Brush = whitespace;
        Editor.Options.ShowSpacesGlyph = "·";
        Editor.Options.ShowTabsGlyph = "→";
    }

    private void ApplySettings(UserSettings settings)
    {
        var options = Editor.Options;
        options.ShowSpaces = options.ShowTabs = settings.Whitespace == WhitespaceMode.Always;
        _selectionWhitespace.IsEnabled = settings.Whitespace == WhitespaceMode.Selection;
        options.HighlightCurrentLine = settings.HighlightCurrentLine;
        Editor.ShowLineNumbers = settings.ShowLineNumbers;
        if (settings.ShowLineNumbers && Editor.TextArea.LeftMargins is [var lineNumbers, ..])
            lineNumbers.Margin = new Avalonia.Thickness(8, 0, 12, 0);

        Editor.WordWrap = settings.WordWrap;
        Editor.FontFamily = new FontFamily(settings.FontFamily);
        Editor.FontSize = settings.FontSize;
        Editor.TextArea.TextView.InvalidateLayer(_selectionWhitespace.Layer);
    }

    private void ShowDiagnostics()
    {
        _diagnostics.Diagnostics = _shownDocument?.Diagnostics ?? [];
        Editor.TextArea.TextView.InvalidateLayer(_diagnostics.Layer);
    }

    /// <summary>Tooltip com a mensagem do diagnostic sob o ponteiro (código + mensagem).</summary>
    private void OnPointerHover(object? sender, Avalonia.Input.PointerEventArgs e)
    {
        if (Editor.Document is not { } document || Editor.GetPositionFromPoint(e.GetPosition(Editor)) is not { } position)
            return;

        var offset = document.GetOffset(position.Location);
        if (_diagnostics.At(document, offset) is not { } diagnostic)
            return;

        ToolTip.SetTip(Editor, diagnostic.Code is { } code ? $"{code}: {diagnostic.Message}" : diagnostic.Message);
        ToolTip.SetIsOpen(Editor, true);
    }

    private void ApplyIndentation(Indentation indentation)
    {
        Editor.Options.ConvertTabsToSpaces = indentation.InsertSpaces;
        Editor.Options.IndentationSize = indentation.InsertSpaces ? indentation.Size : indentation.TabWidth;
    }

    /// <summary>
    /// Troca o binding de Backspace do AvaloniaEdit: numa indentação só de espaços apaga um nível inteiro.
    /// O primeiro binding do comando consome a tecla mesmo sem tratar, então o caso comum é refeito aqui.
    /// </summary>
    private void InstallIndentBackspace()
    {
        var bindings = Editor.TextArea.DefaultInputHandler.Editing.CommandBindings;
        if (bindings.FirstOrDefault(binding => binding.Command == AvaloniaEdit.EditingCommands.Backspace) is { } original)
            bindings.Remove(original);

        bindings.Add(new AvaloniaEdit.RoutedCommandBinding(
            AvaloniaEdit.EditingCommands.Backspace,
            (_, e) =>
            {
                Backspace();
                e.Handled = true;
            },
            (_, e) =>
            {
                e.CanExecute = !Editor.IsReadOnly;
                e.Handled = true;
            }));
    }

    private void Backspace()
    {
        var area = Editor.TextArea;
        var document = area.Document;
        if (document is null)
            return;

        if (!area.Selection.IsEmpty)
        {
            area.Selection.ReplaceSelectionWithText(string.Empty);
            return;
        }

        var offset = area.Caret.Offset;
        if (offset == 0)
            return;

        var line = document.GetLineByOffset(offset);
        if (offset == line.Offset && line.PreviousLine is { } previous)
        {
            document.Remove(previous.EndOffset, previous.DelimiterLength);
            return;
        }

        var indentation = _shownDocument?.Indentation ?? Indentation.FromSettings(UserSettings.Default);
        var length = indentation.BackspaceLength(document.GetText(line.Offset, offset - line.Offset));
        if (length == 0)
            length = offset - AvaloniaEdit.Document.TextUtilities.GetNextCaretPosition(
                document, offset, AvaloniaEdit.Document.LogicalDirection.Backward, AvaloniaEdit.Document.CaretPositioningMode.Normal);

        if (length > 0)
            document.Remove(offset - length, length);
    }

    private void Attach(EditorWorkspaceViewModel? viewModel)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.NavigationRequested -= OnNavigationRequested;
        }

        _viewModel = viewModel;
        if (viewModel is null)
            return;

        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        viewModel.NavigationRequested += OnNavigationRequested;
        ApplySettings(viewModel.Settings);
        ShowDocument(viewModel.ActiveTab);
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorWorkspaceViewModel.ActiveTab))
            ShowDocument(_viewModel?.ActiveTab);
        else if (e.PropertyName == nameof(EditorWorkspaceViewModel.Settings) && _viewModel is not null)
            ApplySettings(_viewModel.Settings);
    }

    private void OnShownDocumentPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorDocumentViewModel.Indentation) && _shownDocument is { } document)
            ApplyIndentation(document.Indentation);
        else if (e.PropertyName == nameof(EditorDocumentViewModel.Diagnostics))
            ShowDiagnostics();
    }

    private void ShowDocument(EditorDocumentViewModel? document)
    {
        if (!ReferenceEquals(_shownDocument, document))
        {
            if (_shownDocument is not null)
                _shownDocument.PropertyChanged -= OnShownDocumentPropertyChanged;

            _shownDocument = document;
            if (document is not null)
            {
                document.PropertyChanged += OnShownDocumentPropertyChanged;
                ApplyIndentation(document.Indentation);
            }

            ShowDiagnostics();
        }

        if (document is null)
        {
            Editor.Document = new AvaloniaEdit.Document.TextDocument();
            return;
        }

        if (ReferenceEquals(Editor.Document, document.Document))
            return;

        Editor.Document = document.Document;
        _textMate.SetGrammar(CodeTheme.ScopeForExtension(document.Extension));
        var caret = document.Caret;
        Editor.TextArea.Caret.Position = new AvaloniaEdit.TextViewPosition(caret.Line + 1, caret.Character + 1);
        Dispatcher.UIThread.Post(() => Editor.Focus(), DispatcherPriority.Input);
    }

    private void OnNavigationRequested(EditorNavigation navigation)
    {
        ShowDocument(navigation.Document);
        var line = Math.Clamp(navigation.Position.Line + 1, 1, Editor.Document.LineCount);
        Editor.TextArea.Caret.Position = new AvaloniaEdit.TextViewPosition(line, navigation.Position.Character + 1);
        Editor.ScrollTo(line, navigation.Position.Character + 1);
        Dispatcher.UIThread.Post(() => Editor.Focus(), DispatcherPriority.Input);
    }

    private void PushCaret()
    {
        if (_viewModel?.ActiveTab is { } document && ReferenceEquals(document.Document, Editor.Document))
        {
            var position = Editor.TextArea.Caret.Position;
            document.Caret = new TextPosition(Math.Max(0, position.Line - 1), Math.Max(0, position.Column - 1));
        }
    }
}