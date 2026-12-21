using Avalonia.Controls;
using Avalonia.VisualTree;

using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;

namespace Csharp.Editor.App.Infrastructure;

/// <summary>Ações de edição padrão, aplicadas ao controle de texto que tem o foco.</summary>
internal enum TextEditAction
{
    Undo,
    Redo,
    Cut,
    Copy,
    Paste,
}

/// <summary>Seleção do editor de código focado.</summary>
internal readonly record struct EditorSelection(TextDocument Document, int Start, int Length);

/// <summary>
/// Desfazer, refazer e área de transferência valem para qualquer campo de texto focado (editor de
/// código ou <see cref="TextBox"/>), como num app nativo. Os comandos <c>edit.*</c> passam por aqui.
/// </summary>
internal interface IFocusedText
{
    bool CanExecute(TextEditAction action);

    void Execute(TextEditAction action);

    /// <summary>Seleção do editor de código, quando ele tem o foco.</summary>
    EditorSelection? EditorSelection { get; }
}

internal sealed class AvaloniaFocusedText : IFocusedText
{
    public TopLevel? Owner { get; set; }

    public EditorSelection? EditorSelection =>
        FocusedEditor() is { Document: { } document } editor
            ? new EditorSelection(document, editor.SelectionStart, editor.SelectionLength)
            : null;

    public bool CanExecute(TextEditAction action)
    {
        if (FocusedEditor() is { } editor)
        {
            return action switch
            {
                TextEditAction.Undo => editor.CanUndo,
                TextEditAction.Redo => editor.CanRedo,
                TextEditAction.Cut => editor.CanCut,
                TextEditAction.Copy => editor.CanCopy,
                _ => editor.CanPaste,
            };
        }

        return Focused() is TextBox box && action switch
        {
            TextEditAction.Undo => box.CanUndo,
            TextEditAction.Redo => box.CanRedo,
            TextEditAction.Cut => box.CanCut,
            TextEditAction.Copy => box.CanCopy,
            _ => box.CanPaste,
        };
    }

    public void Execute(TextEditAction action)
    {
        if (FocusedEditor() is { } editor)
        {
            _ = action switch
            {
                TextEditAction.Undo => editor.Undo(),
                TextEditAction.Redo => editor.Redo(),
                TextEditAction.Cut => Run(editor.Cut),
                TextEditAction.Copy => Run(editor.Copy),
                _ => Run(editor.Paste),
            };
            return;
        }

        if (Focused() is not TextBox box)
            return;

        switch (action)
        {
            case TextEditAction.Undo:
                box.Undo();
                break;
            case TextEditAction.Redo:
                box.Redo();
                break;
            case TextEditAction.Cut:
                box.Cut();
                break;
            case TextEditAction.Copy:
                box.Copy();
                break;
            default:
                box.Paste();
                break;
        }
    }

    private static bool Run(Action action)
    {
        action();
        return true;
    }

    private object? Focused() => Owner?.FocusManager?.GetFocusedElement();

    private TextEditor? FocusedEditor() => Focused() switch
    {
        TextEditor editor => editor,
        TextArea area => area.FindAncestorOfType<TextEditor>(),
        _ => null,
    };
}