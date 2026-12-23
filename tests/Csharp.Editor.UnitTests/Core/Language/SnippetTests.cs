using Csharp.Editor.Core.Language;

namespace Csharp.Editor.UnitTests.Core.Language;

public sealed class SnippetTests
{
    [Theory(DisplayName = "Deve expandir o snippet com o texto padrão das paradas e o cursor na primeira")]
    [InlineData("/// <summary>\n/// $0\n/// </summary>", "/// <summary>\n/// \n/// </summary>", 18)]
    [InlineData("Foo(${1:valor}, $2)$0", "Foo(valor, )", 4)]
    [InlineData("a${1}b", "ab", 1)]
    [InlineData("sem paradas", "sem paradas", 11)]
    [InlineData("${1:x ${2:y}} fim", "x y fim", 0)]
    [Trait("Category", "Success")]
    public void Expand_ShouldReplaceStopsAndPlaceCaret(string snippet, string text, int caret)
    {
        // Act
        var expanded = Snippet.Expand(snippet);

        // Assert
        expanded.Text.ShouldBe(text);
        expanded.Caret.ShouldBe(caret);
    }

    [Theory(DisplayName = "Deve manter cifrão escapado, solto ou sem fechar como texto")]
    [InlineData(@"preço \$1", "preço $1", 8)]
    [InlineData("custa $ dez", "custa $ dez", 11)]
    [InlineData("${1:aberto", "${1:aberto", 10)]
    [Trait("Category", "Failed")]
    public void Expand_EscapedOrInvalid_ShouldKeepText(string snippet, string text, int caret)
    {
        // Act
        var expanded = Snippet.Expand(snippet);

        // Assert
        expanded.Text.ShouldBe(text);
        expanded.Caret.ShouldBe(caret);
    }
}