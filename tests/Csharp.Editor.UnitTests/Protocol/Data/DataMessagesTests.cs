using System.Text.Json;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;
using Csharp.Editor.Protocol.Data;
using Csharp.Editor.UnitTests.Fakers.Core;

namespace Csharp.Editor.UnitTests.Protocol.Data;

public sealed class DataMessagesTests
{
    [Fact(DisplayName = "Deve atravessar o JSON com o perfil inteiro e enums como texto")]
    [Trait("Category", "Success")]
    public void Serialize_OpenParams_ShouldRoundTrip()
    {
        // Arrange
        var profile = ConnectionProfileFaker.Of(DatabaseKind.Oracle).Generate() with { Access = AccessMode.ReadOnly, DefaultSchema = "APP" };

        // Act
        var json = JsonSerializer.Serialize(new OpenParams(profile), DataJsonContext.Default.OpenParams);
        var back = JsonSerializer.Deserialize(json, DataJsonContext.Default.OpenParams);

        // Assert
        json.ShouldContain("\"kind\":\"Oracle\"");
        json.ShouldContain("\"access\":\"ReadOnly\"");
        back.ShouldNotBeNull().Profile.ShouldBe(profile);
    }

    [Fact(DisplayName = "Deve levar o erro de domínio com tipo e código")]
    [Trait("Category", "Failed")]
    public void From_FailedResult_ShouldCarryError()
    {
        // Arrange
        Result<ExecutionResult> failed = Error.Conflict(new Faker().Lorem.Sentence(), DataCodes.WriteRefused);

        // Act
        var reply = DataReply<ExecutionResult>.From(failed);
        var json = JsonSerializer.Serialize(reply, DataJsonContext.Default.DataReplyExecutionResult);
        var error = JsonSerializer.Deserialize(json, DataJsonContext.Default.DataReplyExecutionResult)!.Error!.ToError();

        // Assert
        error.Type.ShouldBe(ErrorType.Conflict);
        error.Code.ShouldBe(DataCodes.WriteRefused);
        error.Message.ShouldBe(failed.Error!.Message);
    }

    [Fact(DisplayName = "Deve levar a página com nulos e o id dos valores cortados")]
    [Trait("Category", "Success")]
    public void Serialize_ResultPage_ShouldKeepNullsAndValuesId()
    {
        // Arrange
        var page = new ResultPage([["1", null]], [new CellTruncation(0, 0, 9000)], HasMore: true, HitSizeLimit: false) { ValuesId = "abc" };

        // Act
        var json = JsonSerializer.Serialize(DataReply<ResultPage>.From(page), DataJsonContext.Default.DataReplyResultPage);
        var back = JsonSerializer.Deserialize(json, DataJsonContext.Default.DataReplyResultPage)!.Value!;

        // Assert
        back.Rows.ShouldHaveSingleItem().ShouldBe(["1", null]);
        back.ValuesId.ShouldBe("abc");
        back.Truncated.ShouldHaveSingleItem().FullLength.ShouldBe(9000);
    }
}