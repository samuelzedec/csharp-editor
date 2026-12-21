using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.UnitTests.Core.Diagnostics;

public sealed class ErrorIndexTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "error-index");
    private static readonly string Program = Path.Combine(Root, "src", "Sample.Api", "Program.cs");

    private static EditorDiagnostic Diagnostic(string path, DiagnosticSeverity severity) =>
        new(DocumentUri.FromFilePath(path), new TextRange(new TextPosition(0, 0), new TextPosition(0, 1)), severity, "mensagem");

    [Fact(DisplayName = "Deve marcar o arquivo com erro e todas as pastas acima dele")]
    [Trait("Category", "Success")]
    public void From_Error_ShouldIndexFileAndAncestors()
    {
        // Act
        var index = ErrorIndex.From([Diagnostic(Program, DiagnosticSeverity.Error)]);

        // Assert
        index.FileHasError(Program).ShouldBeTrue();
        index.DirectoryHasError(Path.Combine(Root, "src", "Sample.Api")).ShouldBeTrue();
        index.DirectoryHasError(Path.Combine(Root, "src") + Path.DirectorySeparatorChar).ShouldBeTrue();
        index.DirectoryHasError(Root).ShouldBeTrue();
        index.DirectoryHasError(Path.Combine(Root, "tests")).ShouldBeFalse();
        index.FileHasError(Path.Combine(Root, "src", "Sample.Api", "Outro.cs")).ShouldBeFalse();
    }

    [Fact(DisplayName = "Não deve marcar arquivos que só têm avisos ou dicas")]
    [Trait("Category", "Failed")]
    public void From_WarningsOnly_ShouldBeEmpty()
    {
        // Act
        var index = ErrorIndex.From([Diagnostic(Program, DiagnosticSeverity.Warning), Diagnostic(Program, DiagnosticSeverity.Hint)]);

        // Assert
        index.IsEmpty.ShouldBeTrue();
        index.DirectoryHasError(Root).ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve contar cada arquivo uma vez, sem diferenciar maiúsculas no caminho")]
    [Trait("Category", "Success")]
    public void From_SameFileTwice_ShouldCountOnce()
    {
        // Act
        var index = new ErrorIndex([Program, Program.ToUpperInvariant()]);

        // Assert
        index.FileCount.ShouldBe(1);
        index.FileHasError(Program.ToLowerInvariant()).ShouldBeTrue();
    }
}