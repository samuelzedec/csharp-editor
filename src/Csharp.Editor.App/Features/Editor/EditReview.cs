using AvaloniaEdit.Document;

using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.Core.Editing;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>
/// Edição proposta pelo agente, mostrada na aba no lugar do texto até o usuário decidir. O documento da
/// revisão é outro: o buffer real, o desfazer e o servidor de linguagem não ficam sabendo dela.
/// </summary>
internal sealed partial class EditReview : ObservableObject
{
    public EditReview(string filePath, LineDiff diff, bool isNewFile)
    {
        (FilePath, Diff, IsNewFile) = (filePath, diff, isNewFile);
        Document = new TextDocument(string.Join('\n', diff.Lines.Select(line => line.Text)));
        Document.UndoStack.SizeLimit = 0;
    }

    public string FilePath { get; }

    public LineDiff Diff { get; }

    public bool IsNewFile { get; }

    public TextDocument Document { get; }

    public string Title => IsNewFile ? "O Claude quer criar este arquivo" : "O Claude quer editar este arquivo";

    /// <summary>Conversa que pediu a edição, quando há mais de uma aberta.</summary>
    public string? Source { get; init; }

    public string? SourceText => Source is { } source ? $"na conversa “{source}”" : null;

    public string AddedText => $"+{Diff.Added}";

    public string RemovedText => $"−{Diff.Removed}";

    /// <summary>Outras edições esperando a vez.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WaitingText))]
    public partial int Waiting { get; set; }

    public string? WaitingText => Waiting switch
    {
        0 => null,
        1 => "mais 1 na fila",
        _ => $"mais {Waiting} na fila",
    };

    /// <summary>Aceita: só falta o agente gravar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPending))]
    public partial bool IsApplying { get; set; }

    public bool IsPending => !IsApplying;

    /// <summary>Caixa de "Pedir ajuste" aberta.</summary>
    [ObservableProperty]
    public partial bool IsCommenting { get; set; }

    [ObservableProperty]
    public partial string Comment { get; set; } = string.Empty;
}