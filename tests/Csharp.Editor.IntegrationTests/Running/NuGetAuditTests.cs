using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Text;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Protocol.Dotnet;

namespace Csharp.Editor.IntegrationTests.Running;

/// <summary>Auditoria do NuGet no build real da <c>AuditSolution</c> (ver <c>EXPECTED.md</c>).</summary>
public sealed class NuGetAuditTests
{
    [Fact(DisplayName = "Deve trazer o NU1903 do pacote vulnerável como aviso no .csproj, com o build bem-sucedido")]
    [Trait("Category", "Failed")]
    public async Task Build_VulnerablePackage_ShouldReportNu1903()
    {
        // Arrange
        using var workspace = SampleWorkspace.Copy("AuditSolution");
        var project = workspace.PathOf("src/Audit.Lib/Audit.Lib.csproj");

        // Act
        var report = await new SolutionBuilder().BuildAsync(workspace.PathOf("AuditSolution.slnx"), null, TestContext.Current.CancellationToken);

        // Assert
        report.IsSuccess.ShouldBeTrue(report.IsFailure ? report.Error.Message : null);
        var audit = report.Diagnostics.ShouldHaveSingleItem();
        audit.Code.ShouldBe("NU1903");
        audit.Severity.ShouldBe(DiagnosticSeverity.Warning);
        audit.Uri.ShouldBe(DocumentUri.FromFilePath(RealPath.Of(project)));
        audit.Message.ShouldContain("System.Text.Json");
    }
}