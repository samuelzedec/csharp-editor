using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Dotnet;

namespace Csharp.Editor.UnitTests.Protocol.Dotnet;

public sealed class MsBuildDiagnosticsTests
{
    private const string Root = "/s";

    [Fact(DisplayName = "Deve ler erro do compilador com arquivo, linha, coluna, código e mensagem sem o projeto")]
    [Trait("Category", "Success")]
    public void Parse_CompilerError_ShouldReadEveryPart()
    {
        // Act
        var diagnostic = MsBuildDiagnostics.Parse("/s/src/Calc/Calc.cs(12,5): error CS0103: The name 'x' does not exist in the current context [/s/src/Calc/Calc.csproj]", Root);

        // Assert
        diagnostic.ShouldNotBeNull();
        diagnostic.Uri.ShouldBe(DocumentUri.FromFilePath("/s/src/Calc/Calc.cs"));
        diagnostic.Range.Start.ShouldBe(new TextPosition(11, 4));
        diagnostic.Severity.ShouldBe(DiagnosticSeverity.Error);
        diagnostic.Code.ShouldBe("CS0103");
        diagnostic.Message.ShouldBe("The name 'x' does not exist in the current context");
        diagnostic.Source.ShouldBe(MsBuildDiagnostics.Source);
    }

    [Fact(DisplayName = "Deve ler o aviso NU1903 da auditoria no .csproj, sem posição")]
    [Trait("Category", "Success")]
    public void Parse_NuGetAuditWarning_ShouldPointToProject()
    {
        // Act
        var diagnostic = MsBuildDiagnostics.Parse("/s/src/Api/Api.csproj : warning NU1903: Package 'Old.Lib' 1.0.0 has a known high severity vulnerability, https://github.com/advisories/GHSA-0000 [/s/App.slnx]", Root);

        // Assert
        diagnostic.ShouldNotBeNull();
        diagnostic.Uri.ShouldBe(DocumentUri.FromFilePath("/s/src/Api/Api.csproj"));
        diagnostic.Range.Start.ShouldBe(new TextPosition(0, 0));
        diagnostic.Severity.ShouldBe(DiagnosticSeverity.Warning);
        diagnostic.Code.ShouldBe("NU1903");
    }

    [Fact(DisplayName = "Deve cair no projeto entre colchetes quando o erro não tem arquivo, como o MSBUILD : error")]
    [Trait("Category", "Success")]
    public void Parse_ErrorWithoutFile_ShouldUseProject()
    {
        // Act
        var diagnostic = MsBuildDiagnostics.Parse("MSBUILD : error MSB1009: Project file does not exist. [/s/src/Api/Api.csproj]", Root);

        // Assert
        diagnostic.ShouldNotBeNull().Uri.ShouldBe(DocumentUri.FromFilePath("/s/src/Api/Api.csproj"));
        diagnostic.Code.ShouldBe("MSB1009");
    }

    [Fact(DisplayName = "Deve resolver caminho relativo a partir da pasta do build")]
    [Trait("Category", "Success")]
    public void Parse_RelativePath_ShouldUseBaseDirectory()
    {
        // Act
        var diagnostic = MsBuildDiagnostics.Parse("src/Calc/Calc.cs(3,1): warning CS0168: The variable 'e' is declared but never used [/s/src/Calc/Calc.csproj]", Root);

        // Assert
        diagnostic.ShouldNotBeNull().Uri.ShouldBe(DocumentUri.FromFilePath("/s/src/Calc/Calc.cs"));
    }

    [Theory(DisplayName = "Deve ignorar linhas que não são erro nem aviso")]
    [Trait("Category", "Failed")]
    [InlineData("  Calc -> /s/src/Calc/bin/Debug/net11.0/Calc.dll")]
    [InlineData("Build succeeded.")]
    [InlineData("    1 Warning(s)")]
    [InlineData("Determining projects to restore...")]
    [InlineData("MSBUILD : error MSB1009: Project file does not exist.")]
    public void Parse_OtherLines_ShouldReturnNull(string line)
    {
        // Act
        var diagnostic = MsBuildDiagnostics.Parse(line, Root);

        // Assert
        diagnostic.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve juntar os repetidos do resumo final e de cada target framework")]
    [Trait("Category", "Success")]
    public void ParseAll_Repeated_ShouldKeepOne()
    {
        // Arrange
        string[] lines =
        [
            "/s/src/Calc/Calc.cs(12,5): error CS0103: The name 'x' does not exist in the current context [/s/src/Calc/Calc.csproj::TargetFramework=net10.0]",
            "/s/src/Calc/Calc.cs(12,5): error CS0103: The name 'x' does not exist in the current context [/s/src/Calc/Calc.csproj::TargetFramework=net11.0]",
            "Build FAILED.",
            "/s/src/Calc/Calc.cs(12,5): error CS0103: The name 'x' does not exist in the current context [/s/src/Calc/Calc.csproj]",
            "/s/src/Calc/Calc.cs(20,9): warning CS0168: The variable 'e' is declared but never used [/s/src/Calc/Calc.csproj]",
        ];

        // Act
        var diagnostics = MsBuildDiagnostics.ParseAll(lines, Root);

        // Assert
        diagnostics.Select(diagnostic => diagnostic.Code).ShouldBe(["CS0103", "CS0168"]);
    }
}