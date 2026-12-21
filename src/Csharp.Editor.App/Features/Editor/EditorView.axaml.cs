using Avalonia.Controls;
using Avalonia.Threading;

using AvaloniaEdit.TextMate;

using Csharp.Editor.Core.Text;

using TextMateSharp.Grammars;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>
/// Um único <c>TextEditor</c> para todas as abas: trocar de aba troca o <c>TextDocument</c> e a
/// gramática TextMate (realce léxico local, sem depender do servidor).
/// </summary>
internal sealed partial class EditorView : UserControl
{
    private static readonly RegistryOptions Registry = new(ThemeName.DarkPlus);
    private readonly TextMate.Installation _textMate;
    private EditorWorkspaceViewModel? _viewModel;

    public EditorView()
    {
        InitializeComponent();
        _textMate = Editor.InstallTextMate(Registry);
        Editor.TextArea.Caret.PositionChanged += (_, _) => PushCaret();
        DataContextChanged += (_, _) => Attach(DataContext as EditorWorkspaceViewModel);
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
        var language = Registry.GetLanguageByExtension(document.Extension);
        _textMate.SetGrammar(language is null ? null : Registry.GetScopeByLanguageId(language.Id));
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