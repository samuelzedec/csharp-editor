using Csharp.Editor.App.Features.Problems;
using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Text;
using Csharp.Editor.UnitTests.Fakers.Core;

namespace Csharp.Editor.UnitTests.App.Features.Problems;

public sealed class ProblemsViewModelTests
{
    [Fact(DisplayName = "Deve listar só erros e avisos, com erros primeiro")]
    [Trait("Category", "Success")]
    public void Apply_MixedSeverities_ShouldShowErrorsThenWarnings()
    {
        // Arrange
        var viewModel = new ProblemsViewModel();
        var uri = DocumentUriFaker.Generate();
        var warning = EditorDiagnosticFaker.WithSeverity(DiagnosticSeverity.Warning).Generate() with { Uri = uri };
        var error = EditorDiagnosticFaker.WithSeverity(DiagnosticSeverity.Error).Generate() with { Uri = uri };
        var hint = EditorDiagnosticFaker.WithSeverity(DiagnosticSeverity.Hint).Generate() with { Uri = uri };

        // Act
        viewModel.Apply(uri, [warning, hint, error]);

        // Assert
        viewModel.Items.Select(item => item.Diagnostic).ShouldBe([error, warning]);
    }

    [Fact(DisplayName = "Deve substituir os diagnósticos do documento e avisar o resumo")]
    [Trait("Category", "Success")]
    public void Apply_SameDocumentTwice_ShouldReplaceAndNotifySummary()
    {
        // Arrange
        var viewModel = new ProblemsViewModel();
        var uri = DocumentUriFaker.Generate();
        DiagnosticSummary? summary = null;
        viewModel.SummaryChanged += value => summary = value;
        viewModel.Apply(uri, EditorDiagnosticFaker.WithSeverity(DiagnosticSeverity.Error).Generate(4).Select(d => d with { Uri = uri }).ToList());

        // Act
        viewModel.Apply(uri, [EditorDiagnosticFaker.WithSeverity(DiagnosticSeverity.Warning).Generate() with { Uri = uri }]);

        // Assert
        viewModel.Items.Count.ShouldBe(1);
        summary.ShouldBe(new DiagnosticSummary(0, 1));
    }

    [Fact(DisplayName = "Deve pedir navegação para o início do diagnóstico")]
    [Trait("Category", "Success")]
    public void Navigate_Item_ShouldRaiseNavigateRequested()
    {
        // Arrange
        var viewModel = new ProblemsViewModel();
        var diagnostic = EditorDiagnosticFaker.WithSeverity(DiagnosticSeverity.Error).Generate();
        viewModel.Apply(diagnostic.Uri, [diagnostic]);
        (DocumentUri Uri, TextPosition Position)? requested = null;
        viewModel.NavigateRequested += (uri, position) => requested = (uri, position);

        // Act
        viewModel.Navigate(viewModel.Items[0]);

        // Assert
        requested.ShouldBe((diagnostic.Uri, diagnostic.Range.Start));
    }

    [Fact(DisplayName = "Deve mostrar o caminho relativo à raiz da solução")]
    [Trait("Category", "Success")]
    public void Apply_WithRoot_ShouldUseRelativePath()
    {
        // Arrange
        var root = Path.Combine(Path.GetTempPath(), new Faker().Random.AlphaNumeric(8));
        var viewModel = new ProblemsViewModel();
        viewModel.SetRoot(root);
        var uri = DocumentUri.FromFilePath(Path.Combine(root, "src", "Program.cs"));
        var diagnostic = EditorDiagnosticFaker.WithSeverity(DiagnosticSeverity.Error).Generate() with { Uri = uri };

        // Act
        viewModel.Apply(uri, [diagnostic]);

        // Assert
        viewModel.Items[0].RelativePath.ShouldBe(Path.Combine("src", "Program.cs"));
        viewModel.Items[0].FileName.ShouldBe("Program.cs");
    }
}
