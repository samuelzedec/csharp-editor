using Csharp.Editor.App.Features.Claude;
using Csharp.Editor.Core.Agent;

namespace Csharp.Editor.UnitTests.App.Features.Claude;

public sealed class ToolCaptionTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "sol");

    [Theory(DisplayName = "Deve nomear a ação no infinitivo, inclusive a de um servidor MCP")]
    [Trait("Category", "Success")]
    [InlineData("Edit", "Editar")]
    [InlineData("Bash", "Executar")]
    [InlineData("mcp__csharp-editor__diagnostics", "Conferir erros e avisos")]
    [InlineData("mcp__github__create_issue", "Usar github › create_issue")]
    [InlineData("Novidade", "Usar Novidade")]
    public void VerbFor_Tool_ShouldReturnCaption(string tool, string expected) =>
        // Act & Assert
        ToolCaption.VerbFor(tool).ShouldBe(expected);

    [Fact(DisplayName = "Deve mostrar o caminho relativo à solução, e o completo quando está fora dela")]
    [Trait("Category", "Success")]
    public void TargetFor_File_ShouldBeRelativeOnlyInsideSolution()
    {
        // Arrange
        var inside = new AgentToolCall("1", "Read", null, Path.Combine(Root, "src", "A.cs"), null);
        var outside = new AgentToolCall("2", "Read", null, Path.Combine(Path.GetTempPath(), "B.cs"), null);

        // Act & Assert
        ToolCaption.TargetFor(inside, Root).ShouldBe(Path.Combine("src", "A.cs"));
        ToolCaption.TargetFor(outside, Root).ShouldBe(outside.FilePath);
    }
}