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

internal sealed partial class ProblemsViewModel : ObservableObject
{
    private readonly Dictionary<DocumentUri, IReadOnlyList<EditorDiagnostic>> _byDocument = [];
    private string? _rootDirectory;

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
        var items = _byDocument.Values
            .SelectMany(list => list)
            .Where(diagnostic => diagnostic.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning)
            .Select(ToItem)
            .OrderBy(item => item.Diagnostic.Severity)
            .ThenBy(item => item.RelativePath, StringComparer.Ordinal)
            .ThenBy(item => item.Line)
            .ThenBy(item => item.Column)
            .ToList();

        Items.Clear();
        foreach (var item in items)
            Items.Add(item);

        var summary = DiagnosticSummary.From(items.Select(item => item.Diagnostic));
        Header = summary is { Errors: 0, Warnings: 0 } ? "Problemas" : $"Problemas ({Infrastructure.Plural.Errors(summary.Errors)}, {Infrastructure.Plural.Warnings(summary.Warnings)})";
        SummaryChanged?.Invoke(summary);
    }

    private ProblemItem ToItem(EditorDiagnostic diagnostic)
    {
        var path = diagnostic.Uri.ToFilePath();
        var fullPath = path.IsSuccess ? path.Value : diagnostic.Uri.Value;
        var relative = path.IsSuccess && _rootDirectory is not null ? Path.GetRelativePath(_rootDirectory, fullPath) : fullPath;
        return new ProblemItem(diagnostic, Path.GetFileName(fullPath), relative);
    }
}