using Csharp.Editor.App.Features.Database;

namespace Csharp.Editor.UnitTests.App.Features.Database;

public sealed class ResultGridTests
{
    [Theory(DisplayName = "Deve achatar a célula numa linha só e cortar no limite")]
    [Trait("Category", "Success")]
    [InlineData("linha 1\nlinha 2", 100, "linha 1↵linha 2")]
    [InlineData("a\tb\r\nc", 100, "a b ↵c")]
    [InlineData("abcdef", 3, "abc")]
    [InlineData("simples", 100, "simples")]
    public void Flatten_Value_ShouldBeSingleLine(string value, int limit, string expected)
    {
        // Act
        var text = ResultGrid.Flatten(value, limit);

        // Assert
        text.ShouldBe(expected);
    }
}