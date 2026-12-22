using Csharp.Editor.App.Features.Search;

namespace Csharp.Editor.UnitTests.App.Features.Search;

public sealed class FuzzyMatchTests
{
    [Theory(DisplayName = "Deve casar letras em ordem, mesmo com lacunas e sem diferenciar maiúsculas")]
    [Trait("Category", "Success")]
    [InlineData("fmt", "Formatar documento")]
    [InlineData("mvm", "MainWindowViewModel.cs")]
    [InlineData("", "qualquer")]
    public void Score_LettersInOrder_ShouldMatch(string query, string text) => FuzzyMatch.Score(query, text).ShouldNotBeNull();

    [Theory(DisplayName = "Não deve casar quando falta letra ou a ordem é outra")]
    [Trait("Category", "Failed")]
    [InlineData("xyz", "Formatar documento")]
    [InlineData("tmf", "Formatar")]
    public void Score_MissingOrOutOfOrder_ShouldNotMatch(string query, string text) => FuzzyMatch.Score(query, text).ShouldBeNull();

    [Fact(DisplayName = "Deve pontuar mais o começo de palavra e as letras seguidas")]
    [Trait("Category", "Success")]
    public void Score_ShouldPreferWordStartsAndRuns()
    {
        // Act
        var wordStarts = FuzzyMatch.Score("mwv", "MainWindowViewModel")!.Value;
        var middle = FuzzyMatch.Score("mwv", "commonwavevalue")!.Value;
        var prefix = FuzzyMatch.Score("abrir", "Abrir solução")!.Value;
        var scattered = FuzzyMatch.Score("abrir", "Alternar barra de reprodução inteira")!.Value;

        // Assert
        wordStarts.ShouldBeGreaterThan(middle);
        prefix.ShouldBeGreaterThan(scattered);
    }
}