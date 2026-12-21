using Csharp.Editor.Core.Common;

namespace Csharp.Editor.UnitTests.Core.Common;

public sealed class ErrorTests
{
    public static TheoryData<Func<string, string?, Error>, ErrorType> Factories => new()
    {
        { Error.Failure, ErrorType.Failure },
        { Error.Validation, ErrorType.Validation },
        { Error.NotFound, ErrorType.NotFound },
        { Error.Conflict, ErrorType.Conflict },
        { Error.Unavailable, ErrorType.Unavailable },
        { Error.Protocol, ErrorType.Protocol },
    };

    [Theory(DisplayName = "Deve criar o erro com o tipo, a mensagem e o código informados")]
    [MemberData(nameof(Factories))]
    [Trait("Category", "Success")]
    public void Factory_WithMessageAndCode_ShouldSetTypeMessageAndCode(Func<string, string?, Error> factory, ErrorType expectedType)
    {
        // Arrange
        var faker = new Faker();
        var message = faker.Lorem.Sentence();
        var code = faker.Random.AlphaNumeric(10);

        // Act
        var error = factory(message, code);

        // Assert
        error.Type.ShouldBe(expectedType);
        error.Message.ShouldBe(message);
        error.Code.ShouldBe(code);
    }
}
