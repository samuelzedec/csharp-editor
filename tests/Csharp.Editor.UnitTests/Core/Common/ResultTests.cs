using Csharp.Editor.Core.Common;

namespace Csharp.Editor.UnitTests.Core.Common;

public sealed class ResultTests
{
    [Fact(DisplayName = "Deve ser sucesso e expor o valor quando criado a partir de um valor")]
    [Trait("Category", "Success")]
    public void Result_FromValue_ShouldBeSuccess()
    {
        // Arrange
        var value = new Faker().System.FilePath();

        // Act
        Result<string> result = value;

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(value);
        result.Error.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve ser falha e expor o erro quando criado a partir de um erro")]
    [Trait("Category", "Failed")]
    public void Result_FromError_ShouldBeFailure()
    {
        // Arrange
        var error = Error.NotFound(new Faker().System.FilePath());

        // Act
        Result<string> result = error;

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBe(error);
    }

    [Fact(DisplayName = "Deve ser sucesso quando o resultado sem valor for criado com Success")]
    [Trait("Category", "Success")]
    public void Result_Success_ShouldBeSuccessWithUnit()
    {
        // Act
        var result = Result.Success();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(Unit.Value);
    }

    [Fact(DisplayName = "Deve ser falha quando o resultado sem valor for convertido de um erro")]
    [Trait("Category", "Failed")]
    public void Result_NonGenericFromError_ShouldBeFailure()
    {
        // Arrange
        var error = Error.Unavailable(new Faker().Lorem.Sentence());

        // Act
        Result result = error;

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBe(error);
    }
}
