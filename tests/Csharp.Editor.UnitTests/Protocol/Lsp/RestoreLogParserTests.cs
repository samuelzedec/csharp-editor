using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Lsp.Diagnostics;

namespace Csharp.Editor.UnitTests.Protocol.Lsp;

public sealed class RestoreLogParserTests
{
    private static readonly string Project = Path.Combine(Path.GetTempPath(), "Broken", "Broken.Packages.csproj");

    [Fact(DisplayName = "Deve ler o erro NU1010 do log de restore no formato do MSBuild, em qualquer idioma")]
    [Trait("Category", "Success")]
    public void Parse_RestoreErrorLine_ShouldReturnProjectDiagnostic()
    {
        // Arrange
        var message = $"[solution/open] [LanguageServerProjectSystem] Restaurando BrokenSolution.slnx: {Project} : error NU1010: The following PackageReference items do not define a corresponding PackageVersion item: Newtonsoft.Json.";

        // Act
        var entry = RestoreLogParser.Parse(message);

        // Assert
        var problem = entry.ShouldBeOfType<RestoreLogEntry.Problem>();
        problem.Project.ShouldBe(DocumentUri.FromFilePath(Project));
        problem.Diagnostic.Code.ShouldBe("NU1010");
        problem.Diagnostic.Severity.ShouldBe(DiagnosticSeverity.Error);
        problem.Diagnostic.Message.ShouldStartWith("The following PackageReference items");
    }

    [Fact(DisplayName = "Deve reconhecer aviso NuGet e projeto restaurado")]
    [Trait("Category", "Success")]
    public void Parse_WarningAndRestoredLines_ShouldClassify()
    {
        // Act
        var warning = RestoreLogParser.Parse($"{Project} : warning NU1603: pacote aproximado");
        var restored = RestoreLogParser.Parse($"Restaurando X:   Restored {Project} (in 7 ms).");

        // Assert
        warning.ShouldBeOfType<RestoreLogEntry.Problem>().Diagnostic.Severity.ShouldBe(DiagnosticSeverity.Warning);
        restored.ShouldBeOfType<RestoreLogEntry.Restored>().Project.ShouldBe(DocumentUri.FromFilePath(Project));
    }

    [Theory(DisplayName = "Deve ignorar linhas de log que não são erro de restore")]
    [InlineData("Projetos inicializados")]
    [InlineData("Program.cs(3,1): error CS0103: nome")]
    [InlineData("Failed to restore /tmp/x/A.csproj (in 0.7 ms).")]
    [Trait("Category", "Failed")]
    public void Parse_OtherLines_ShouldReturnNull(string message)
    {
        // Act
        var entry = RestoreLogParser.Parse(message);

        // Assert
        entry.ShouldBeNull();
    }
}