using Csharp.Editor.Core.Language;
using Csharp.Editor.UnitTests.Fakers.Core;

namespace Csharp.Editor.UnitTests.Core.Language;

public sealed class CompletionFilterTests
{
    [Theory(DisplayName = "Deve aceitar prefixo, prefixo sem caixa e iniciais em CamelCase")]
    [InlineData("StringBuilder", "Str", 4)]
    [InlineData("StringBuilder", "str", 3)]
    [InlineData("StringBuilder", "SB", 2)]
    [InlineData("StringBuilder", "sb", 2)]
    [InlineData("_logger", "l", 2)]
    [InlineData("StringBuilder", "", 1)]
    [Trait("Category", "Success")]
    public void Score_MatchingText_ShouldBePositive(string candidate, string typed, int expected)
    {
        // Act
        var score = CompletionFilter.Score(candidate, typed);

        // Assert
        score.ShouldBe(expected);
    }

    [Theory(DisplayName = "Deve rejeitar texto que não casa nem por prefixo nem por CamelCase")]
    [InlineData("StringBuilder", "Bx")]
    [InlineData("Console", "Cz")]
    [Trait("Category", "Failed")]
    public void Score_NonMatchingText_ShouldBeZero(string candidate, string typed)
    {
        // Act
        var score = CompletionFilter.Score(candidate, typed);

        // Assert
        score.ShouldBe(0);
    }

    [Fact(DisplayName = "Deve ordenar prefixo exato antes de CamelCase e remover o que não casa")]
    [Trait("Category", "Success")]
    public void Apply_MixedEntries_ShouldFilterAndOrder()
    {
        // Arrange
        var camel = CompletionEntryFaker.WithLabel("SomeBuilder");
        var prefix = CompletionEntryFaker.WithLabel("SByte");
        var none = CompletionEntryFaker.WithLabel("Console");

        // Act
        var filtered = CompletionFilter.Apply([camel, none, prefix], "SB");

        // Assert
        filtered.ShouldBe([prefix, camel]);
    }
}
