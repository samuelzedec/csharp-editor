using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Core.Workspace;

namespace Csharp.Editor.App.Features.StatusBar;

internal sealed partial class StatusBarViewModel : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(IsError), nameof(IsBusy))]
    public partial ServerStatus Status { get; set; }

    [ObservableProperty]
    public partial string? ProgressText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CaretText))]
    public partial TextPosition? Caret { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ErrorText))]
    public partial int ErrorCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WarningText))]
    public partial int WarningCount { get; set; }

    public string ErrorText => Infrastructure.Plural.Errors(ErrorCount);

    public string WarningText => Infrastructure.Plural.Warnings(WarningCount);

    [ObservableProperty]
    public partial string? IndentationText { get; set; }

    /// <summary>Abre o painel de configurações na seção Editor (clique em "Espaços: N").</summary>
    public System.Windows.Input.ICommand? OpenIndentationSettings { get; set; }

    /// <summary>Build em andamento (Fase 1E, E2); <c>null</c> sem build.</summary>
    [ObservableProperty]
    public partial string? BuildText { get; set; }

    /// <summary>Cancela o build em andamento (comando <c>run.stop</c>).</summary>
    public System.Windows.Input.ICommand? CancelBuild { get; set; }

    /// <summary>Conexões com escrita sem commit no console SQL; nulo quando não há.</summary>
    [ObservableProperty]
    public partial string? TransactionText { get; set; }

    public string StatusText => Status switch
    {
        ServerStatus.Starting => "Iniciando",
        ServerStatus.LoadingProjects => "Carregando projetos",
        ServerStatus.Ready => "Pronto",
        ServerStatus.Error => "Erro",
        _ => "Parado",
    };

    public bool IsError => Status == ServerStatus.Error;

    public bool IsBusy => Status is ServerStatus.Starting or ServerStatus.LoadingProjects;

    public string CaretText => Caret is { } caret ? $"{caret.Line + 1}:{caret.Character + 1}" : string.Empty;

    public void ApplyProgress(IReadOnlyList<ServerProgress> progress) =>
        ProgressText = progress.Count == 0
            ? null
            : progress[^1] is { } last && last.Message is { Length: > 0 } message && message != last.Title
                ? $"{last.Title}: {message}"
                : progress[^1].Title;

    public void ApplyDiagnostics(DiagnosticSummary summary) =>
        (ErrorCount, WarningCount) = (summary.Errors, summary.Warnings);
}