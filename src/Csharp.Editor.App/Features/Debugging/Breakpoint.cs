using AvaloniaEdit.Document;

using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.Debugging.Debugging;

namespace Csharp.Editor.App.Features.Debugging;

/// <summary>Estado do breakpoint no debugger: ainda não enviado, aceito ou recusado (sem código na linha, condição inválida).</summary>
internal enum BreakpointStatus
{
    Unknown,
    Verified,
    Unverified,
}

/// <summary>
/// Breakpoint numa linha (base 1). Com o arquivo aberto, fica preso ao texto por uma âncora no começo da linha,
/// como os marcadores de teste: acompanha as edições e some se a linha for apagada.
/// </summary>
internal sealed partial class Breakpoint(string filePath, int line, string? condition = null, bool isEnabled = true) : ObservableObject
{
    private TextAnchor? _anchor;
    private int _line = Math.Max(1, line);

    public string FilePath { get; } = filePath;

    public string FileName => Path.GetFileName(FilePath);

    public int Line => _anchor is { IsDeleted: false } anchor ? anchor.Line : _line;

    /// <summary>"Counter.cs:9", para a lista e as mensagens.</summary>
    public string Location => $"{FileName}:{Line}";

    /// <summary>A linha do breakpoint foi apagada no editor.</summary>
    public bool IsDeleted => _anchor?.IsDeleted == true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCondition))]
    public partial string? Condition { get; set; } = string.IsNullOrWhiteSpace(condition) ? null : condition.Trim();

    public bool HasCondition => Condition is not null;

    [ObservableProperty]
    public partial bool IsEnabled { get; set; } = isEnabled;

    [ObservableProperty]
    public partial BreakpointStatus Status { get; set; }

    /// <summary>Motivo dado pelo debugger quando ele não aceita o breakpoint.</summary>
    [ObservableProperty]
    public partial string? Message { get; set; }

    public BreakpointRequest ToRequest() => new(Line, Condition);

    /// <summary>
    /// Prende ao documento aberto; a linha passa a seguir as edições. A âncora fica no fim do texto da linha:
    /// apagar a linha inteira a apaga, e Enter no começo da linha leva o breakpoint junto com o código.
    /// </summary>
    public void Attach(TextDocument document)
    {
        var line = Math.Clamp(Line, 1, document.LineCount);
        _anchor = document.CreateAnchor(document.GetLineByNumber(line).EndOffset);
        _anchor.MovementType = AnchorMovementType.BeforeInsertion;
        _anchor.SurviveDeletion = false;
    }

    /// <summary>O arquivo fechou: guarda a linha atual e solta a âncora.</summary>
    public void Detach()
    {
        _line = Line;
        _anchor = null;
    }

    /// <summary>A linha pode ter mudado por uma edição: avisa a lista.</summary>
    public void RefreshLine()
    {
        OnPropertyChanged(nameof(Line));
        OnPropertyChanged(nameof(Location));
    }

    partial void OnConditionChanged(string? value)
    {
        if (value is not null && string.IsNullOrWhiteSpace(value))
            Condition = null;
        else if (value is not null && value != value.Trim())
            Condition = value.Trim();
    }
}