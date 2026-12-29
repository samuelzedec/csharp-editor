using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

using AvaloniaEdit.TextMate;

using Csharp.Editor.App.Features.Settings;
using Csharp.Editor.App.Features.Tests;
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
    private readonly DiffRenderer _diff = new();
    private readonly DiffMargin _diffMargin = new();
    private CancellationTokenSource? _completionRequest;
    private CancellationTokenSource? _hoverRequest;
    private AvaloniaEdit.CodeCompletion.CompletionWindow? _completionWindow;
    private EditorWorkspaceViewModel? _viewModel;
    private EditorDocumentViewModel? _shownDocument;
    private readonly LightbulbMargin _lightbulb = new();
    private readonly TestMargin _testMargin = new();
    private readonly Debugging.BreakpointMargin _breakpointMargin = new();
    private readonly Debugging.ExecutionLineRenderer _executionLine = new();
    private Debugging.BreakpointsViewModel? _breakpoints;
    private ContextMenu? _quickActionsMenu;
    private QuickActionsViewModel? _quickActions;
    private RenameViewModel? _rename;
    private Avalonia.Controls.Primitives.Popup? _renamePopup;

    public EditorView()
    {
        InitializeComponent();
        _textMate = Editor.InstallTextMate(CodeTheme);
        _selectionWhitespace = new SelectionWhitespaceRenderer(Editor.TextArea);
        Editor.TextArea.TextView.BackgroundRenderers.Add(_executionLine);
        Editor.TextArea.TextView.BackgroundRenderers.Add(_selectionWhitespace);
        Editor.TextArea.TextView.BackgroundRenderers.Add(_diagnostics);
        Editor.TextArea.TextView.BackgroundRenderers.Add(_diff);
        Editor.TextArea.TextView.PointerHover += OnPointerHover;
        Editor.TextArea.TextView.PointerHoverStopped += (_, _) =>
        {
            _hoverRequest?.Cancel();
            ToolTip.SetIsOpen(Editor, false);
        };
        Editor.TextArea.TextEntered += OnTextEntered;
        Editor.TextArea.AddHandler(PointerPressedEvent, OnPointerPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Editor.TextArea.SelectionChanged += (_, _) =>
        {
            PushSelection();
            if (_selectionWhitespace.IsEnabled)
                Editor.TextArea.TextView.InvalidateLayer(_selectionWhitespace.Layer);
        };
        ApplyThemeColors();
        InstallIndentBackspace();
        Editor.TextArea.Caret.PositionChanged += (_, _) => PushCaret();
        PlaceLightbulb();
        _lightbulb.Clicked += () =>
        {
            Editor.Focus();
            _ = _quickActions?.RequestAsync();
        };
        _testMargin.MarkerClicked += ShowTestMenu;
        _breakpointMargin.LineClicked += line =>
        {
            if (_shownDocument is { } shown && _viewModel?.ToggleBreakpoint is { } toggle)
            {
                var location = new Debugging.BreakpointLocation(shown.FilePath, line);
                if (toggle.CanExecute(location))
                    toggle.Execute(location);
            }
        };
        _breakpointMargin.BreakpointMenuRequested += ShowBreakpointMenu;
        Editor.TextArea.TextView.ScrollOffsetChanged += (_, _) => _quickActionsMenu?.Close();
        InitializeMarkdown();
        DataContextChanged += (_, _) => Attach(DataContext as EditorWorkspaceViewModel);
        ReviewComment.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && ReviewComment.IsVisible)
                Dispatcher.UIThread.Post(() => ReviewComment.Focus(), DispatcherPriority.Input);
        };
    }

    /// <summary>Fundo, texto, seleção, cursor e números de linha vêm das cores do próprio tema.</summary>
    private void ApplyThemeColors()
    {
        Editor.Background = CodeTheme.Brush("editor.background") ?? Editor.Background;
        Editor.Foreground = CodeTheme.Brush("editor.foreground") ?? Editor.Foreground;
        Editor.LineNumbersForeground = CodeTheme.Brush("editorLineNumber.foreground") ?? Editor.LineNumbersForeground;
        Editor.TextArea.SelectionBrush = CodeTheme.Brush("editor.selectionBackground") ?? Editor.TextArea.SelectionBrush;
        Editor.TextArea.CaretBrush = CodeTheme.Brush("editorCursor.foreground") ?? Editor.TextArea.CaretBrush;
        Editor.TextArea.TextView.Margin = new Avalonia.Thickness(2, 0, 0, 0);
        Editor.TextArea.TextView.CurrentLineBackground = CodeTheme.Brush("editor.lineHighlightBackground");
        Editor.TextArea.TextView.CurrentLineBorder = new Pen(Brushes.Transparent);
        Editor.Options.HighlightCurrentLine = true;
        if (Editor.TextArea.LeftMargins is [var lineNumbers, ..])
            lineNumbers.Margin = new Avalonia.Thickness(8, 0, 4, 0);

        var whitespace = CodeTheme.Brush("editorWhitespace.foreground") ?? Brushes.Gray;
        Editor.TextArea.TextView.NonPrintableCharacterBrush = whitespace;
        _selectionWhitespace.Brush = whitespace;
        Editor.Options.ShowSpacesGlyph = "·";
        Editor.Options.ShowTabsGlyph = "→";
    }

    /// <summary>
    /// A lâmpada fica junto da numeração, antes da linha pontilhada, para o código começar logo
    /// depois da linha. Ligar a numeração recoloca número e linha no começo da lista de margens,
    /// então a posição é refeita a cada mudança.
    /// </summary>
    private void PlaceLightbulb()
    {
        var margins = Editor.TextArea.LeftMargins;
        margins.Remove(_breakpointMargin);
        margins.Remove(_lightbulb);
        margins.Remove(_testMargin);
        var index = Editor.ShowLineNumbers ? Math.Min(1, margins.Count) : 0;
        margins.Insert(index, _breakpointMargin);
        margins.Insert(index + 1, _lightbulb);
        margins.Insert(index + 2, _testMargin);
    }

    /// <summary>Marcadores de teste do documento mostrado; na revisão de edição não há marcadores.</summary>
    private void ShowTestMarkers()
    {
        _testMargin.Markers = _shownDocument is { Review: null } shown ? shown.TestMarkers : [];
        _testMargin.InvalidateMeasure();
    }

    /// <summary>
    /// Breakpoints e linha parada do documento mostrado. A margem só aparece em C#; na revisão de edição não
    /// há breakpoints.
    /// </summary>
    private void ShowBreakpoints()
    {
        var shown = _shownDocument is { Review: null, LanguageId: not null } document ? document : null;
        _breakpointMargin.IsVisible = shown is not null && _breakpoints is not null;
        _breakpointMargin.Breakpoints = shown is not null && _breakpoints is { } breakpoints ? breakpoints.In(shown.FilePath) : [];
        _breakpointMargin.ExecutionLine = shown?.Execution?.Line;
        (_executionLine.Line, _executionLine.IsException) = (shown?.Execution?.Line, shown?.Execution?.IsException == true);
        Editor.TextArea.TextView.InvalidateLayer(_executionLine.Layer);
    }

    private void OnBreakpointsChanged(string filePath)
    {
        if (_shownDocument is { } shown && Debugging.BreakpointsViewModel.SamePath(shown.FilePath, filePath))
            ShowBreakpoints();
    }

    /// <summary>
    /// Opções do breakpoint, como o popup do Rider: habilitado, condição e remover. A condição vale ao fechar
    /// o popup, para o debugger não receber cada tecla.
    /// </summary>
    private void ShowBreakpointMenu(Debugging.Breakpoint breakpoint, Avalonia.Point point)
    {
        var enabled = new CheckBox { Content = "Habilitado", IsChecked = breakpoint.IsEnabled };
        enabled.IsCheckedChanged += (_, _) => breakpoint.IsEnabled = enabled.IsChecked == true;
        var condition = new TextBox { Text = breakpoint.Condition, PlaceholderText = "Condição (ex.: value == 2)", Width = 260 };
        var remove = new Button { Content = "Remover", Command = _viewModel?.RemoveBreakpoint, CommandParameter = breakpoint, HorizontalAlignment = HorizontalAlignment.Right };
        var panel = new StackPanel { Spacing = 8, Margin = new Avalonia.Thickness(4) };
        panel.Children.Add(new TextBlock { Text = $"Breakpoint em {breakpoint.Location}", FontWeight = FontWeight.SemiBold });
        panel.Children.Add(enabled);
        panel.Children.Add(condition);
        if (breakpoint.Message is { } message)
            panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 260, Opacity = 0.7 });

        panel.Children.Add(remove);
        var flyout = new Flyout { Content = panel, Placement = PlacementMode.Pointer };
        remove.Click += (_, _) => flyout.Hide();
        flyout.Closed += (_, _) =>
        {
            breakpoint.Condition = condition.Text;
            Editor.Focus();
        };
        flyout.ShowAt(_breakpointMargin, showAtPointer: true);
        Dispatcher.UIThread.Post(() => condition.Focus(), DispatcherPriority.Input);
    }

    /// <summary>Menu Executar do marcador: executar ou depurar (o processo de teste abre no painel Depurar).</summary>
    private void ShowTestMenu(TestMarker marker, Avalonia.Point point)
    {
        var run = new MenuItem
        {
            Header = marker.IsClass ? $"Executar os testes de {marker.ClassName}" : $"Executar {marker.MethodName}",
            Command = _viewModel?.RunTestMarker,
            CommandParameter = marker,
        };
        var debug = new MenuItem
        {
            Header = marker.IsClass ? $"Depurar os testes de {marker.ClassName}" : $"Depurar {marker.MethodName}",
            Command = _viewModel?.DebugTestMarker,
            CommandParameter = marker,
        };
        var menu = new ContextMenu
        {
            ItemsSource = new List<Control> { run, debug },
            Placement = PlacementMode.Bottom,
            PlacementRect = new Avalonia.Rect(point, new Avalonia.Size(1, 1)),
            PlacementTarget = _testMargin,
        };
        menu.Closed += (_, _) => Editor.Focus();
        menu.Open(_testMargin);
    }

    private void ApplySettings(UserSettings settings)
    {
        var options = Editor.Options;
        options.ShowSpaces = options.ShowTabs = settings.Whitespace == WhitespaceMode.Always;
        _selectionWhitespace.IsEnabled = settings.Whitespace == WhitespaceMode.Selection;
        options.HighlightCurrentLine = settings.HighlightCurrentLine;
        ShowLineNumbers();
        Editor.WordWrap = settings.WordWrap;
        Editor.FontFamily = new FontFamily(Infrastructure.CodeFonts.Resolve(settings.FontFamily));
        Editor.FontSize = settings.FontSize;
        Editor.TextArea.TextView.InvalidateLayer(_selectionWhitespace.Layer);
    }

    /// <summary>Na revisão, a margem do diff ocupa o lugar dos números de linha: os do documento não valem.</summary>
    private void ShowLineNumbers()
    {
        var margins = Editor.TextArea.LeftMargins;
        margins.Remove(_diffMargin);
        _diffMargin.Lines = _shownDocument?.Review?.Diff.Lines ?? [];
        Editor.ShowLineNumbers = _shownDocument?.Review is null && _viewModel?.Settings.ShowLineNumbers != false;
        PlaceLightbulb();
        if (_shownDocument?.Review is not null)
            margins.Insert(0, _diffMargin);
        else if (Editor.ShowLineNumbers && margins is [var lineNumbers, ..])
            lineNumbers.Margin = new Avalonia.Thickness(8, 0, 4, 0);
    }

    private void ShowDiagnostics()
    {
        _diagnostics.Diagnostics = _shownDocument is { Review: null } shown ? shown.Diagnostics : [];
        Editor.TextArea.TextView.InvalidateLayer(_diagnostics.Layer);
    }

    /// <summary>
    /// Tooltip com o diagnostic sob o ponteiro e o hover do servidor (assinatura e documentação). O hover
    /// anterior é cancelado quando o ponteiro se move.
    /// </summary>
    private async void OnPointerHover(object? sender, Avalonia.Input.PointerEventArgs e)
    {
        try
        {
            if (Editor.Document is not { } document || _shownDocument is not { Review: null } shown || Editor.GetPositionFromPoint(e.GetPosition(Editor)) is not { } position)
                return;

            _hoverRequest?.Cancel();
            var request = _hoverRequest = new CancellationTokenSource();
            var offset = document.GetOffset(position.Location);
            var diagnosticText = _diagnostics.At(document, offset) is { } diagnostic
                ? diagnostic.Code is { } code ? $"{code}: {diagnostic.Message}" : diagnostic.Message
                : null;
            if (diagnosticText is not null)
                ShowToolTip(diagnosticText);

            if (_viewModel is null)
                return;

            var hover = await _viewModel.HoverAsync(shown, new TextPosition(position.Line - 1, position.Column - 1), request.Token);
            if (request.IsCancellationRequested || hover.IsFailure || hover.Value is not { } info)
                return;

            ShowToolTip(diagnosticText is null ? info.Text : $"{diagnosticText}\n\n{info.Text}");
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void ShowToolTip(string text)
    {
        ToolTip.SetTip(Editor, new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 560 });
        ToolTip.SetIsOpen(Editor, true);
    }

    /// <summary>
    /// <c>Cmd+clique</c> (macOS) ou <c>Ctrl+clique</c>: gesto de mouse que executa o comando
    /// <c>editor.goToDefinition</c> na posição clicada.
    /// </summary>
    private void OnPointerPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        var modifier = OperatingSystem.IsMacOS() ? Avalonia.Input.KeyModifiers.Meta : Avalonia.Input.KeyModifiers.Control;
        if (!e.KeyModifiers.HasFlag(modifier) || !e.GetCurrentPoint(Editor).Properties.IsLeftButtonPressed
            || Editor.GetPositionFromPoint(e.GetPosition(Editor)) is not { } position || _viewModel?.GoToDefinition is not { } command)
            return;

        Editor.TextArea.Caret.Position = position;
        var target = new TextPosition(position.Line - 1, position.Column - 1);
        if (command.CanExecute(target))
            command.Execute(target);

        e.Handled = true;
    }

    /// <summary>Gatilhos de completion: <c>.</c> e o primeiro caractere de um identificador.</summary>
    private void OnTextEntered(object? sender, Avalonia.Input.TextInputEventArgs e)
    {
        if (_viewModel?.Metrics is { } metrics && TopLevel.GetTopLevel(this) is { } topLevel)
        {
            var typedAt = System.Diagnostics.Stopwatch.GetTimestamp();
            topLevel.RequestAnimationFrame(_ => metrics.AddKeystroke(System.Diagnostics.Stopwatch.GetElapsedTime(typedAt).TotalMilliseconds));
        }

        if (AutoInsertTrigger(e.Text) is { } trigger)
        {
            _ = AutoInsertAsync(trigger);
            return;
        }

        if (e.Text is not { Length: 1 } text || _completionWindow is not null)
            return;

        var typed = text[0];
        if (typed == '.')
        {
            _ = ShowCompletionAsync(typed);
            return;
        }

        var offset = Editor.TextArea.Caret.Offset;
        var previous = offset >= 2 ? Editor.Document.GetCharAt(offset - 2) : ' ';
        if ((char.IsLetter(typed) || typed == '_') && !IsIdentifierChar(previous))
            _ = ShowCompletionAsync(trigger: null);
    }

    /// <summary>
    /// <c>/</c> que fecha um <c>///</c> sozinho na linha, ou Enter depois de uma linha <c>///</c>: o Roslyn
    /// devolve o modelo do comentário de documentação ou a continuação com <c>///</c>.
    /// </summary>
    private char? AutoInsertTrigger(string? text)
    {
        var caret = Editor.TextArea.Caret;
        var line = Editor.Document.GetLineByNumber(caret.Line);
        if (text == "/")
            return Editor.Document.GetText(line.Offset, caret.Offset - line.Offset).TrimStart() == "///" ? '/' : null;

        if (text is not ("\n" or "\r\n" or "\r") || line.PreviousLine is not { } previous)
            return null;

        return Editor.Document.GetText(previous).TrimStart().StartsWith("///", StringComparison.Ordinal) ? '\n' : null;
    }

    /// <summary>Aplica o que o servidor inserir, se o texto e o cursor não mudaram enquanto ele respondia.</summary>
    private async Task AutoInsertAsync(char typed)
    {
        if (_viewModel is null || _shownDocument is not { } document)
            return;

        var caret = Editor.TextArea.Caret;
        var (offset, length) = (caret.Offset, Editor.Document.TextLength);
        var result = await _viewModel.AutoInsertAsync(document, new TextPosition(caret.Line - 1, caret.Column - 1), typed, CancellationToken.None);
        if (result.IsFailure || result.Value is not { } edit || !ReferenceEquals(document, _shownDocument)
            || caret.Offset != offset || Editor.Document.TextLength != length)
            return;

        caret.Offset = ServerEdits.Apply(Editor.Document, edit);
    }

    private static bool IsIdentifierChar(char value) => char.IsLetterOrDigit(value) || value == '_';

    private int WordStart(int offset)
    {
        var start = offset;
        while (start > 0 && IsIdentifierChar(Editor.Document.GetCharAt(start - 1)))
            start--;

        return start;
    }

    /// <summary>
    /// Pede completion ao servidor e abre o popup. Um pedido novo cancela o anterior
    /// (<c>$/cancelRequest</c>); resposta que chega depois do cursor sair da palavra é descartada.
    /// </summary>
    private async Task ShowCompletionAsync(char? trigger)
    {
        if (_viewModel is null || _shownDocument is not { } document || !_viewModel.CanComplete(document))
            return;

        _completionRequest?.Cancel();
        var request = _completionRequest = new CancellationTokenSource();
        var caret = Editor.TextArea.Caret;
        var start = WordStart(caret.Offset);
        var line = caret.Line;
        try
        {
            var result = await _viewModel.CompletionAsync(document, new TextPosition(caret.Line - 1, caret.Column - 1), trigger, request.Token);
            var now = Editor.TextArea.Caret.Offset;
            if (request.IsCancellationRequested || !ReferenceEquals(document, _shownDocument) || caret.Line != line || now < start
                || result.IsFailure || result.Value.Items.Count == 0)
                return;

            _completionWindow?.Close();
            var window = new AvaloniaEdit.CodeCompletion.CompletionWindow(Editor.TextArea) { StartOffset = start, EndOffset = now, CloseWhenCaretAtBeginning = trigger is null };
            var items = result.Value.Items;
            for (var i = 0; i < items.Count; i++)
                window.CompletionList.CompletionData.Add(new CompletionItemData(items[i], items.Count - i, _viewModel.ResolveAsync, request.Token));

            window.Closed += (_, _) =>
            {
                if (_completionWindow == window)
                    _completionWindow = null;
            };
            _completionWindow = window;
            window.Show();
            if (now > start)
                window.CompletionList.SelectItem(Editor.Document.GetText(start, now - start));
        }
        catch (OperationCanceledException)
        {
        }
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
            _viewModel.CompletionRequested -= OnCompletionRequested;
        }

        if (_quickActions is not null)
        {
            _quickActions.PropertyChanged -= OnQuickActionsPropertyChanged;
            _quickActions.MenuRequested -= ShowQuickActions;
            _quickActions = null;
        }

        if (_rename is not null)
        {
            _rename.PropertyChanged -= OnRenamePropertyChanged;
            _rename = null;
        }

        if (_breakpoints is not null)
            _breakpoints.FileChanged -= OnBreakpointsChanged;

        _breakpoints = viewModel?.Breakpoints;
        if (_breakpoints is not null)
            _breakpoints.FileChanged += OnBreakpointsChanged;

        _viewModel = viewModel;
        if (viewModel is null)
            return;

        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        viewModel.NavigationRequested += OnNavigationRequested;
        viewModel.CompletionRequested += OnCompletionRequested;
        if (viewModel.QuickActions is { } quickActions)
        {
            _quickActions = quickActions;
            quickActions.PropertyChanged += OnQuickActionsPropertyChanged;
            quickActions.MenuRequested += ShowQuickActions;
            ShowLightbulb();
        }

        if (viewModel.Rename is { } rename)
        {
            _rename = rename;
            rename.PropertyChanged += OnRenamePropertyChanged;
        }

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
        else if (e.PropertyName == nameof(EditorDocumentViewModel.TestMarkers))
            ShowTestMarkers();
        else if (e.PropertyName == nameof(EditorDocumentViewModel.Execution))
            ShowBreakpoints();
        else if (e.PropertyName == nameof(EditorDocumentViewModel.Review))
            ShowDocument(_shownDocument);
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

            ShowMarkdown(document);
        }

        ApplyMarkdownMode();
        ShowDiagnostics();
        ShowLineNumbers();
        ShowLightbulb();
        ShowTestMarkers();
        ShowBreakpoints();
        if (document?.Review is not null)
        {
            _rename?.Cancel();
            _quickActionsMenu?.Close();
        }

        _diff.Lines = document?.Review?.Diff.Lines ?? [];
        Editor.IsReadOnly = document?.Review is not null;
        Editor.Options.HighlightCurrentLine = document?.Review is null && _viewModel?.Settings.HighlightCurrentLine != false;
        if (document is null)
        {
            Editor.Document = new AvaloniaEdit.Document.TextDocument();
            return;
        }

        var text = document.Review?.Document ?? document.Document;
        if (ReferenceEquals(Editor.Document, text))
            return;

        Editor.Document = text;
        _textMate.SetGrammar(CodeTheme.ScopeForFile(document.Title));
        if (document.Review is { } review)
        {
            var firstChange = Math.Max(1, review.Diff.FirstChange + 1);
            Editor.TextArea.Caret.Position = new AvaloniaEdit.TextViewPosition(firstChange, 1);
            Dispatcher.UIThread.Post(() => Editor.ScrollTo(firstChange, 1), DispatcherPriority.Background);
            return;
        }

        var caret = document.Caret;
        Editor.TextArea.Caret.Position = new AvaloniaEdit.TextViewPosition(caret.Line + 1, caret.Character + 1);

        // A prévia vem de um clique no explorer: o foco fica lá, para as setas seguirem na árvore.
        if (!document.IsPreview)
            Dispatcher.UIThread.Post(() => Editor.Focus(), DispatcherPriority.Input);
    }

    private void OnRenamePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(RenameViewModel.Session))
            return;

        if (_rename?.Session is { } session)
            ShowRename(session);
        else
            CloseRename();
    }

    /// <summary>
    /// Caixa de edição sobre o nome (como no Rider). Enter/Esc são os comandos <c>rename.confirm</c> e
    /// <c>rename.cancel</c> no contexto <c>renameFocus</c>; perder o foco cancela.
    /// </summary>
    private void ShowRename(RenameSession session)
    {
        CloseRename();
        if (!ReferenceEquals(session.Document, _shownDocument))
            return;

        var textView = Editor.TextArea.TextView;
        var start = session.Target.Range.Start;
        var end = session.Target.Range.End;
        Editor.ScrollTo(start.Line + 1, start.Character + 1);
        textView.EnsureVisualLines();
        var topLeft = textView.GetVisualPosition(new AvaloniaEdit.TextViewPosition(start.Line + 1, start.Character + 1), AvaloniaEdit.Rendering.VisualYPosition.LineTop);
        var bottomRight = textView.GetVisualPosition(new AvaloniaEdit.TextViewPosition(end.Line + 1, end.Character + 1), AvaloniaEdit.Rendering.VisualYPosition.LineBottom);
        var offset = new Avalonia.Vector(-textView.HorizontalOffset, -textView.VerticalOffset);
        var nameRect = new Avalonia.Rect(topLeft + offset, bottomRight + offset);

        var box = new TextBox
        {
            Text = session.NewName,
            FontFamily = Editor.FontFamily,
            FontSize = Editor.FontSize,
            MinWidth = Math.Max(nameRect.Width + 48, 120),
            MinHeight = 0,
            Padding = new Avalonia.Thickness(2, 0),
        };
        Commands.CommandScope.SetContext(box, Commands.CommandContexts.Rename);
        box.TextChanged += (_, _) => session.NewName = box.Text ?? string.Empty;

        var popup = new Avalonia.Controls.Primitives.Popup
        {
            Child = box,
            PlacementTarget = textView,
            Placement = PlacementMode.AnchorAndGravity,
            PlacementAnchor = Avalonia.Controls.Primitives.PopupPositioning.PopupAnchor.TopLeft,
            PlacementGravity = Avalonia.Controls.Primitives.PopupPositioning.PopupGravity.BottomRight,
            PlacementRect = nameRect,
            HorizontalOffset = -3,
            IsLightDismissEnabled = true,
        };
        popup.Closed += (_, _) =>
        {
            if (_renamePopup == popup)
            {
                _renamePopup = null;
                _rename?.Cancel();
            }

            Editor.Focus();
        };
        ((ISetLogicalParent)popup).SetParent(this);
        _renamePopup = popup;
        popup.IsOpen = true;
        Dispatcher.UIThread.Post(() =>
        {
            box.Focus();
            box.SelectAll();
        }, DispatcherPriority.Input);
    }

    private void CloseRename()
    {
        if (_renamePopup is not { } popup)
            return;

        _renamePopup = null;
        popup.IsOpen = false;
        ((ISetLogicalParent)popup).SetParent(null);
    }

    private void OnQuickActionsPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => ShowLightbulb();

    private void ShowLightbulb()
    {
        _lightbulb.Line = _shownDocument is { Review: null } && _quickActions?.LightbulbLine is { } line ? line + 1 : null;
        _lightbulb.IsFix = _quickActions?.LightbulbIsFix == true;
    }

    /// <summary>
    /// Menu de ações rápidas logo abaixo do cursor: correções, separador, refatorações; grupos viram
    /// submenu. Fecha se o texto mudar ou a área rolar (a ação seria para outra versão do documento).
    /// </summary>
    private void ShowQuickActions(QuickActionsMenu menu)
    {
        if (!ReferenceEquals(menu.Document, _shownDocument) || _quickActions is not { } quickActions)
            return;

        _quickActionsMenu?.Close();
        var items = BuildItems(menu, menu.Actions, quickActions);
        if (menu.Problem is not null)
        {
            if (items.Count > 0)
                items.Add(new Separator());

            var fix = new MenuItem { Header = "Corrigir com Claude" };
            fix.Click += (_, _) => quickActions.FixProblem(menu);
            items.Add(fix);
        }

        foreach (var command in menu.Commands)
        {
            if (items.Count > 0 && ReferenceEquals(command, menu.Commands[0]))
                items.Add(new Separator());

            var item = new MenuItem { Header = command.Title };
            item.Click += (_, _) => command.Command.Execute(null);
            items.Add(item);
        }

        var textView = Editor.TextArea.TextView;
        var caret = Editor.TextArea.Caret.CalculateCaretRectangle().Translate(new Avalonia.Vector(-textView.HorizontalOffset, -textView.VerticalOffset));
        var contextMenu = new ContextMenu
        {
            ItemsSource = items,
            Placement = PlacementMode.Bottom,
            PlacementRect = caret,
            PlacementTarget = textView,
        };

        void Close(EditorDocumentViewModel _, int __, IReadOnlyList<TextChange> ___) => contextMenu.Close();
        menu.Document.ChangesReady += Close;
        contextMenu.Closed += (_, _) =>
        {
            menu.Document.ChangesReady -= Close;
            if (_quickActionsMenu == contextMenu)
                _quickActionsMenu = null;

            Editor.Focus();
        };
        _quickActionsMenu = contextMenu;
        contextMenu.Open(textView);
    }

    private static List<Control> BuildItems(QuickActionsMenu menu, IReadOnlyList<Csharp.Editor.Core.Language.CodeActionEntry> actions, QuickActionsViewModel quickActions)
    {
        List<Control> items = [];
        Csharp.Editor.Core.Language.CodeActionCategory? previous = null;
        foreach (var action in actions)
        {
            if (previous is { } category && category != action.Category)
                items.Add(new Separator());

            previous = action.Category;
            var item = new MenuItem { Header = action.Title, IsEnabled = action.IsEnabled || action.IsGroup };
            if (action.DisabledReason is { } reason)
                ToolTip.SetTip(item, reason);

            if (action.IsGroup)
                item.ItemsSource = BuildItems(menu, action.Children!, quickActions);
            else
                item.Click += (_, _) => _ = quickActions.ApplyAsync(menu, action);

            items.Add(item);
        }

        return items;
    }

    private void OnCompletionRequested() => _ = ShowCompletionAsync(trigger: null);

    private void OnNavigationRequested(EditorNavigation navigation)
    {
        ShowDocument(navigation.Document);
        if (navigation.Document.Review is not null)
            return;

        var line = Math.Clamp(navigation.Position.Line + 1, 1, Editor.Document.LineCount);
        Editor.TextArea.Caret.Position = new AvaloniaEdit.TextViewPosition(line, navigation.Position.Character + 1);
        Editor.ScrollTo(line, navigation.Position.Character + 1);
        Dispatcher.UIThread.Post(() => Editor.Focus(), DispatcherPriority.Input);
    }

    private void PushSelection()
    {
        if (_viewModel?.ActiveTab is not { } document || !ReferenceEquals(document.Document, Editor.Document))
            return;

        if (Editor.TextArea.Selection.IsEmpty)
        {
            document.Selection = null;
            return;
        }

        var start = Editor.Document.GetLocation(Editor.SelectionStart);
        var end = Editor.Document.GetLocation(Editor.SelectionStart + Editor.SelectionLength);
        document.Selection = new Csharp.Editor.Core.Text.TextRange(new(start.Line - 1, start.Column - 1), new(end.Line - 1, end.Column - 1));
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