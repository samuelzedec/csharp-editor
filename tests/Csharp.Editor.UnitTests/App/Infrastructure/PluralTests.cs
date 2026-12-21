using Csharp.Editor.App.Infrastructure;

namespace Csharp.Editor.UnitTests.App.Infrastructure;

public sealed class PluralTests
{
    [Theory(DisplayName = "Deve pluralizar contagens de erros e avisos em pt-br")]
    [InlineData(0, "0 erros", "0 avisos")]
    [InlineData(1, "1 erro", "1 aviso")]
    [InlineData(2, "2 erros", "2 avisos")]
    [Trait("Category", "Success")]
    public void Errors_And_Warnings_ShouldUseCorrectForm(int count, string errors, string warnings)
    {
        // Act & Assert
        Plural.Errors(count).ShouldBe(errors);
        Plural.Warnings(count).ShouldBe(warnings);
    }
}