using Csharp.Editor.Protocol.Dotnet;
using Csharp.Editor.UnitTests.Testing;

namespace Csharp.Editor.UnitTests.Protocol.Dotnet;

public sealed class SolutionBuilderTests
{
    [Fact(DisplayName = "Deve avisar o progresso uma vez por projeto compilado")]
    [Trait("Category", "Success")]
    public async Task BuildAsync_Success_ShouldReportEachProject()
    {
        // Arrange
        var cli = new FakeDotnetCli(_ => new DotnetCommandResult(0,
        [
            "  Determining projects to restore...",
            "  Calc -> /s/src/Calc/bin/Debug/net11.0/Calc.dll",
            "  Calc -> /private/s/src/Calc/bin/Debug/net11.0/Calc.dll",
            "  NUnit.Tests -> /s/tests/NUnit.Tests/bin/Debug/net11.0/NUnit.Tests.dll",
        ]));
        List<BuildProgress> progress = [];

        // Act
        var result = await new SolutionBuilder(cli).BuildAsync("/s/TestSolution.slnx", progress.Add, TestContext.Current.CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        progress.ShouldBe([new BuildProgress(1, "Calc"), new BuildProgress(2, "NUnit.Tests")]);
        cli.Calls.ShouldHaveSingleItem()[0].ShouldBe("build");
        result.Diagnostics.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve falhar com as linhas de erro do MSBuild quando o build quebra")]
    [Trait("Category", "Failed")]
    public async Task BuildAsync_CompileError_ShouldReturnErrorLines()
    {
        // Arrange
        var cli = new FakeDotnetCli(_ => new DotnetCommandResult(1,
        [
            "/s/src/Calc/Calculadora.cs(3,5): error CS0103: The name 'x' does not exist in the current context [/s/src/Calc/Calc.csproj]",
            "/s/src/Calc/Calculadora.cs(3,5): error CS0103: The name 'x' does not exist in the current context [/s/src/Calc/Calc.csproj]",
        ]));

        // Act
        var result = await new SolutionBuilder(cli).BuildAsync("/s/TestSolution.slnx", null, TestContext.Current.CancellationToken);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(SolutionBuilder.BuildFailedCode);
        result.Error.Message.Split('\n').Count(line => line.Contains("CS0103", StringComparison.Ordinal)).ShouldBe(1);
        result.Diagnostics.ShouldHaveSingleItem().Code.ShouldBe("CS0103");
    }
}