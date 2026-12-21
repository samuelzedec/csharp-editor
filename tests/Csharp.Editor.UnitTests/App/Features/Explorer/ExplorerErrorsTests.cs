using Csharp.Editor.App.Features.Explorer;
using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Protocol.Roslyn;

namespace Csharp.Editor.UnitTests.App.Features.Explorer;

/// <summary>Critério da Fase 1A: erro em Program.cs sublinha o arquivo, Sample.Api, src e a solução.</summary>
public sealed class ExplorerErrorsTests : IDisposable
{
    private static readonly string SolutionRoot = Path.Combine(RepositoryRoot(), "samples", "SampleSolution");
    private static readonly string Program = Path.Combine(SolutionRoot, "src", "Sample.Api", "Program.cs");

    private readonly ExplorerViewModel _explorer = new();

    [Fact(DisplayName = "Deve sublinhar arquivo, projeto, pasta de solução e solução no modo Solução, e limpar ao corrigir")]
    [Trait("Category", "Success")]
    public async Task ApplyErrors_SolutionMode_ShouldMarkAncestorsAndClear()
    {
        // Arrange
        await _explorer.LoadAsync(SolutionTarget.Resolve(Path.Combine(SolutionRoot, "SampleSolution.slnx")).Value!);
        await _explorer.RevealAsync(Program);

        // Act
        _explorer.ApplyErrors(new ErrorIndex([Program]));
        var marked = Marked();
        _explorer.ApplyErrors(ErrorIndex.Empty);

        // Assert
        marked.ShouldBe(["SampleSolution", "src", "Sample.Api", "Program.cs"], ignoreOrder: true);
        Marked().ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve sublinhar src, Sample.Api e o arquivo no modo Sistema de arquivos, inclusive nós expandidos depois")]
    [Trait("Category", "Success")]
    public async Task ApplyErrors_FileSystemMode_ShouldMarkFoldersAndNewNodes()
    {
        // Arrange
        await _explorer.LoadAsync(SolutionTarget.Resolve(Path.Combine(SolutionRoot, "SampleSolution.slnx")).Value!);
        await _explorer.ToggleViewAsync();

        // Act
        _explorer.ApplyErrors(new ErrorIndex([Program]));
        var beforeExpand = Marked();
        await _explorer.RevealAsync(Program);

        // Assert
        beforeExpand.ShouldBe(["src"]);
        Marked().ShouldBe(["src", "Sample.Api", "Program.cs"], ignoreOrder: true);
        _explorer.Nodes.Single(node => node.Name == "Sample.Domain").HasErrors.ShouldBeFalse();
    }

    public void Dispose() => _explorer.Dispose();

    private List<string> Marked() => [.. _explorer.Nodes.Where(node => node.HasErrors).Select(node => node.Name)];

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Csharp.Editor.slnx")))
                return directory.FullName;
        }

        throw new InvalidOperationException("Raiz do repositório não encontrada.");
    }
}