using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

using AvaloniaEdit.TextMate;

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
    private EditorWorkspaceViewModel? _viewModel;

    public EditorView()
    {
        InitializeComponent();
        _textMate = Editor.InstallTextMate(CodeTheme);
        ApplyThemeColors();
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
        ShowDocument(viewModel.ActiveTab);
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorWorkspaceViewModel.ActiveTab))
            ShowDocument(_viewModel?.ActiveTab);
    }

    private void ShowDocument(EditorDocumentViewModel? document)
    {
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