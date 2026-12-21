using AvaloniaEdit.Document;

using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.UnitTests.App.Features.Editor;

public sealed class DiagnosticsRendererTests
{
    private static readonly DocumentUri Uri = DocumentUri.FromFilePath(Path.Combine(Path.GetTempPath(), "A.cs"));

    private static EditorDiagnostic Diagnostic(int line, int start, int end, DiagnosticSeverity severity = DiagnosticSeverity.Error) =>
        new(Uri, new TextRange(new TextPosition(line, start), new TextPosition(line, end)), severity, "msg", "CS0103");

    [Fact(DisplayName = "Deve converter o intervalo do diagnostic em deslocamentos do documento")]
    [Trait("Category", "Success")]
    public void SegmentOf_Range_ShouldMapToOffsets()
    {
        // Arrange
        var document = new TextDocument("class A\n{\n    nmae;\n}");

        // Act
        var segment = DiagnosticsRenderer.SegmentOf(document, Diagnostic(2, 4, 8))!;

        // Assert
        document.GetText(segment).ShouldBe("nmae");
    }

    [Fact(DisplayName = "Deve alargar intervalo vazio para um caractere e limitar posições fora do texto")]
    [Trait("Category", "Failed")]
    public void SegmentOf_EmptyOrOutOfRange_ShouldStayVisible()
    {
        // Arrange
        var document = new TextDocument("ab\ncd");

        // Act
        var empty = DiagnosticsRenderer.SegmentOf(document, Diagnostic(0, 1, 1))!;
        var beyond = DiagnosticsRenderer.SegmentOf(document, Diagnostic(9, 0, 3))!;

        // Assert
        empty.Length.ShouldBe(1);
        beyond.EndOffset.ShouldBe(document.TextLength);
        beyond.Length.ShouldBe(1);
    }

    [Fact(DisplayName = "Deve escolher o diagnostic mais grave sob o ponteiro e ignorar dicas")]
    [Trait("Category", "Success")]
    public void At_OverlappingDiagnostics_ShouldPreferMostSevere()
    {
        // Arrange
        var document = new TextDocument("var nmae = 1;");
        var renderer = new DiagnosticsRenderer
        {
            Diagnostics = [Diagnostic(0, 0, 13, DiagnosticSeverity.Hint), Diagnostic(0, 4, 8, DiagnosticSeverity.Warning), Diagnostic(0, 4, 8)],
        };

        // Act
        var hovered = renderer.At(document, 5);
        var outside = renderer.At(document, 11);

        // Assert
        hovered!.Severity.ShouldBe(DiagnosticSeverity.Error);
        outside.ShouldBeNull();
    }
}