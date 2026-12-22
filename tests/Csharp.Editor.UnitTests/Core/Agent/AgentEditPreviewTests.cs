using Csharp.Editor.Core.Agent;

namespace Csharp.Editor.UnitTests.Core.Agent;

public sealed class AgentEditPreviewTests
{
    private static AgentEditRequest Edit(string oldText, string newText, bool replaceAll = false) =>
        new("t1", "Edit", "/A.cs", oldText, newText, replaceAll);

    [Fact(DisplayName = "Deve trocar o trecho mesmo com o arquivo em CRLF e o pedido em LF")]
    [Trait("Category", "Success")]
    public void Apply_CrlfFile_ShouldReplaceText()
    {
        // Act
        var text = AgentEditPreview.Apply(Edit("b\nc", "X"), "a\r\nb\r\nc\r\nd");

        // Assert
        text.ShouldBe("a\nX\nd");
    }

    [Theory(DisplayName = "Deve trocar a primeira ocorrência ou todas, conforme o pedido")]
    [Trait("Category", "Success")]
    [InlineData(false, "y x")]
    [InlineData(true, "y y")]
    public void Apply_RepeatedText_ShouldHonorReplaceAll(bool replaceAll, string expected)
    {
        // Act
        var text = AgentEditPreview.Apply(Edit("x", "y", replaceAll), "x x");

        // Assert
        text.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve usar o conteúdo inteiro quando o pedido é gravar o arquivo")]
    [Trait("Category", "Success")]
    public void Apply_Write_ShouldReturnContent()
    {
        // Act
        var text = AgentEditPreview.Apply(new AgentWriteRequest("t1", "Write", "/A.cs", "novo\r\n"), "antigo");

        // Assert
        text.ShouldBe("novo\n");
    }

    [Fact(DisplayName = "Não deve montar prévia quando o trecho não está no arquivo")]
    [Trait("Category", "Failed")]
    public void Apply_TextNotFound_ShouldReturnNull()
    {
        // Act
        var text = AgentEditPreview.Apply(Edit("sumiu", "x"), "a");

        // Assert
        text.ShouldBeNull();
    }
}