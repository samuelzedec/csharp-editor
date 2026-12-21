using Csharp.Editor.Protocol.Roslyn;

namespace Csharp.Editor.UnitTests.Protocol.Roslyn;

public sealed class SolutionTargetTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"target-{Guid.NewGuid():N}");

    public SolutionTargetTests() => Directory.CreateDirectory(_root);

    private string Touch(params string[] relative)
    {
        var path = Path.Combine([_root, .. relative]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Empty);
        return path;
    }

    [Fact(DisplayName = "Deve usar o arquivo de solução quando o caminho for um .slnx")]
    [Trait("Category", "Success")]
    public void Resolve_SolutionFile_ShouldUseSolution()
    {
        // Arrange
        var solution = Touch($"{new Faker().Lorem.Word()}.slnx");

        // Act
        var target = SolutionTarget.Resolve(solution);

        // Assert
        target.IsSuccess.ShouldBeTrue();
        target.Value.SolutionPath.ShouldBe(solution);
        target.Value.RootDirectory.ShouldBe(_root);
    }

    [Fact(DisplayName = "Deve usar a solução única quando o caminho for uma pasta")]
    [Trait("Category", "Success")]
    public void Resolve_FolderWithSingleSolution_ShouldUseSolution()
    {
        // Arrange
        var solution = Touch("App.sln");
        Touch("src", "App", "App.csproj");

        // Act
        var target = SolutionTarget.Resolve(_root);

        // Assert
        target.Value!.SolutionPath.ShouldBe(solution);
    }

    [Fact(DisplayName = "Deve listar os projetos ignorando bin e obj quando a pasta não tiver solução")]
    [Trait("Category", "Success")]
    public void Resolve_FolderWithoutSolution_ShouldListProjectsSkippingBinObj()
    {
        // Arrange
        var app = Touch("src", "App", "App.csproj");
        var lib = Touch("src", "Lib", "Lib.csproj");
        Touch("src", "App", "obj", "Generated.csproj");
        Touch("src", "App", "bin", "Debug", "Copy.csproj");

        // Act
        var target = SolutionTarget.Resolve(_root);

        // Assert
        target.Value!.SolutionPath.ShouldBeNull();
        target.Value.ProjectPaths.ShouldBe([app, lib]);
    }

    [Fact(DisplayName = "Deve falhar quando o arquivo não for uma solução")]
    [Trait("Category", "Failed")]
    public void Resolve_NonSolutionFile_ShouldFail()
    {
        // Arrange
        var file = Touch("Program.cs");

        // Act
        var target = SolutionTarget.Resolve(file);

        // Assert
        target.IsFailure.ShouldBeTrue();
        target.Error.Code.ShouldBe(RoslynCodes.SolutionNotFound);
    }

    [Fact(DisplayName = "Deve falhar quando a pasta não tiver solução nem projetos")]
    [Trait("Category", "Failed")]
    public void Resolve_EmptyFolder_ShouldFail()
    {
        // Act
        var target = SolutionTarget.Resolve(_root);

        // Assert
        target.IsFailure.ShouldBeTrue();
        target.Error.Code.ShouldBe(RoslynCodes.SolutionNotFound);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
