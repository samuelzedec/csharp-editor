using System.Collections.ObjectModel;
using System.Windows.Input;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.App.Features.Problems;

internal sealed record ProblemItem(EditorDiagnostic Diagnostic, string FileName, string RelativePath)
{
    public int Line => Diagnostic.Range.Start.Line + 1;
    public int Column => Diagnostic.Range.Start.Character + 1;
    public string Code => Diagnostic.Code ?? string.Empty;
    public string Message => Diagnostic.Message;
    public bool IsError => Diagnostic.Severity == DiagnosticSeverity.Error;
    public bool IsWarning => Diagnostic.Severity == DiagnosticSeverity.Warning;
    public string SeverityGlyph => Diagnostic.Severity switch
    {
        DiagnosticSeverity.Error => "●",
        DiagnosticSeverity.Warning => "▲",
        _ => "ℹ",
    };
}

/// <summary>
/// Painel Problemas: os diagnostics do servidor de linguagem (aba Código) e, separados, os do último
/// <c>dotnet build</c> (aba Build, Fase 1E), inclusive os <c>NU*</c> de restore e auditoria.
/// </summary>
internal sealed partial class ProblemsViewModel : ObservableObject
{
    private readonly Dictionary<DocumentUri, IReadOnlyList<EditorDiagnostic>> _byDocument = [];
    private IReadOnlyList<EditorDiagnostic> _build = [];
    private string? _rootDirectory;

    /// <summary>A lista mostra os diagnostics do build no lugar dos do servidor.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCodeSelected))]
    public partial bool IsBuildSelected { get; set; }

    public bool IsCodeSelected
    {
        get => !IsBuildSelected;
        set => IsBuildSelected = !value;
    }

    [ObservableProperty]
    public partial string CodeHeader { get; private set; } = "Código";

    [ObservableProperty]
    public partial string BuildHeader { get; private set; } = "Build";

    /// <summary>Já houve um build nesta solução (a aba Build só aparece depois).</summary>
    [ObservableProperty]
    public partial bool HasBuild { get; private set; }

    partial void OnIsBuildSelectedChanged(bool value) => Rebuild();

    public ObservableCollection<ProblemItem> Items { get; } = [];

    [ObservableProperty]
    public partial ProblemItem? SelectedItem { get; set; }

    [ObservableProperty]
    public partial string Header { get; private set; } = "Problemas";

    /// <summary>"Corrigir com Claude", com o diagnostic como parâmetro.</summary>
    public ICommand? FixProblem { get; set; }

    public event Action<DocumentUri, TextPosition>? NavigateRequested;

    public event Action<DiagnosticSummary>? SummaryChanged;

    public void SetRoot(string? rootDirectory)
    {
        _rootDirectory = rootDirectory;
        _byDocument.Clear();
        _build = [];
        HasBuild = false;
        IsBuildSelected = false;
        Rebuild();
    }

    public void Apply(DocumentUri document, IReadOnlyList<EditorDiagnostic> diagnostics)
    {
        if (diagnostics.Count == 0)
            _byDocument.Remove(document);
        else
            _byDocument[document] = diagnostics;

        Rebuild();
    }

    /// <summary>Troca os diagnostics do build pelos do build que acabou de terminar.</summary>
    public void ApplyBuild(IReadOnlyList<EditorDiagnostic> diagnostics)
    {
        _build = diagnostics;
        HasBuild = true;
        Rebuild();
    }

    /// <summary>Diagnostics do servidor de linguagem (o sublinhado do explorer e a status bar vêm deles).</summary>
    public IEnumerable<EditorDiagnostic> All => _byDocument.Values.SelectMany(list => list);

    [RelayCommand]
    public void Navigate(ProblemItem? item)
    {
        item ??= SelectedItem;
        if (item is not null)
            NavigateRequested?.Invoke(item.Diagnostic.Uri, item.Diagnostic.Range.Start);
    }

    private void Rebuild()
    {
        var code = Sorted(All);
        var build = Sorted(_build);
        var shown = IsBuildSelected ? build : code;
        Items.Clear();
        foreach (var item in shown)
            Items.Add(item);

        var summary = DiagnosticSummary.From(code.Select(item => item.Diagnostic));
        var buildSummary = DiagnosticSummary.From(build.Select(item => item.Diagnostic));
        CodeHeader = Count("Código", summary);
        BuildHeader = Count("Build", buildSummary);
        var headerSummary = IsBuildSelected ? buildSummary : summary;
        Header = headerSummary is { Errors: 0, Warnings: 0 } ? "Problemas" : $"Problemas ({Infrastructure.Plural.Errors(headerSummary.Errors)}, {Infrastructure.Plural.Warnings(headerSummary.Warnings)})";
        SummaryChanged?.Invoke(summary);
    }

    private List<ProblemItem> Sorted(IEnumerable<EditorDiagnostic> diagnostics) =>
        [.. diagnostics
            .Where(diagnostic => diagnostic.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning)
            .Select(ToItem)
            .OrderBy(item => item.Diagnostic.Severity)
            .ThenBy(item => item.RelativePath, StringComparer.Ordinal)
            .ThenBy(item => item.Line)
            .ThenBy(item => item.Column)];

    private static string Count(string title, DiagnosticSummary summary) =>
        summary.Errors + summary.Warnings == 0 ? title : $"{title} ({summary.Errors + summary.Warnings})";

    private ProblemItem ToItem(EditorDiagnostic diagnostic)
    {
        var path = diagnostic.Uri.ToFilePath();
        var fullPath = path.IsSuccess ? path.Value : diagnostic.Uri.Value;
        var relative = path.IsSuccess && _rootDirectory is not null ? Path.GetRelativePath(_rootDirectory, fullPath) : fullPath;
        return new ProblemItem(diagnostic, Path.GetFileName(fullPath), relative);
    }
}