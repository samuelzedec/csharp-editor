using Csharp.Editor.App.Features.Claude;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.UnitTests.App.Features.Claude;

public sealed class FileLinkTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "sol");

    [Theory(DisplayName = "Deve abrir o arquivo na linha citada, nos formatos que o Claude usa")]
    [Trait("Category", "Success")]
    [InlineData("src/Order.cs:12", 11)]
    [InlineData("src/Order.cs#L12", 11)]
    [InlineData("src/Order.cs:12-20", 11)]
    [InlineData("src/Order.cs#L12-L20", 11)]
    public void Parse_WithLine_ShouldReturnZeroBasedPosition(string text, int line)
    {
        // Act
        var link = FileLink.Parse(text, Root);

        // Assert
        link.ShouldBe(new FileLink(Path.Combine(Root, "src", "Order.cs"), new TextPosition(line, 0)));
    }

    [Fact(DisplayName = "Deve decodificar espaços e abrir sem posição quando não há linha")]
    [Trait("Category", "Success")]
    public void Parse_EscapedPathWithoutLine_ShouldReturnPath()
    {
        // Act
        var link = FileLink.Parse("src/Meu%20Arquivo.cs", Root);

        // Assert
        link.ShouldBe(new FileLink(Path.Combine(Root, "src", "Meu Arquivo.cs"), null));
    }
}