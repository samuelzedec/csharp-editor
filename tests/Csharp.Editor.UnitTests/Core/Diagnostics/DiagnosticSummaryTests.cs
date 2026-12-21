using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.UnitTests.Fakers.Core;

namespace Csharp.Editor.UnitTests.Core.Diagnostics;

public sealed class DiagnosticSummaryTests
{
    [Fact(DisplayName = "Deve contar erros e avisos e ignorar informações e dicas")]
    [Trait("Category", "Success")]
    public void From_MixedDiagnostics_ShouldCountErrorsAndWarnings()
    {
        // Arrange
        var errors = EditorDiagnosticFaker.WithSeverity(DiagnosticSeverity.Error).Generate(3);
        var warnings = EditorDiagnosticFaker.WithSeverity(DiagnosticSeverity.Warning).Generate(2);
        var infos = EditorDiagnosticFaker.WithSeverity(DiagnosticSeverity.Information).Generate(4);
        var hints = EditorDiagnosticFaker.WithSeverity(DiagnosticSeverity.Hint).Generate(1);

        // Act
        var summary = DiagnosticSummary.From([.. errors, .. warnings, .. infos, .. hints]);

        // Assert
        summary.ShouldBe(new DiagnosticSummary(3, 2));
    }
}
