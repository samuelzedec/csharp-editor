using System.Text.Json;

using Csharp.Editor.Protocol.Agent;

namespace Csharp.Editor.UnitTests.Protocol.Agent;

public sealed class ClaudeControlTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    [Fact(DisplayName = "Deve ler a resposta de sucesso com o conteúdo e o id do pedido")]
    [Trait("Category", "Success")]
    public void Response_Success_ShouldKeepBody()
    {
        // Act
        var response = ClaudeControl.Response(Json("""{"type":"control_response","response":{"subtype":"success","request_id":"ide-1","response":{"model":"x"}}}"""));

        // Assert
        response.ShouldNotBeNull();
        response.RequestId.ShouldBe("ide-1");
        response.Error.ShouldBeNull();
        response.Body!.Value.GetProperty("model").GetString().ShouldBe("x");
    }

    [Theory(DisplayName = "Deve ignorar o que não é resposta a um pedido da IDE")]
    [Trait("Category", "Failed")]
    [InlineData("""{"type":"result"}""")]
    [InlineData("""{"type":"control_response"}""")]
    [InlineData("""{"type":"control_response","response":{"subtype":"success"}}""")]
    [InlineData("""{"type":"control_request","request_id":"x","request":{"subtype":"can_use_tool"}}""")]
    public void Response_NotAResponse_ShouldReturnNull(string message)
    {
        // Act
        var response = ClaudeControl.Response(Json(message));

        // Assert
        response.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve descartar modelos sem valor e sem esforço declarado, sem falhar")]
    [Trait("Category", "Failed")]
    public void Capabilities_OddModels_ShouldBeTolerant()
    {
        // Arrange
        var initialize = Json("""{"models":[{"displayName":"Sem valor"},"texto",{"value":"opus","supportsEffort":true,"supportedEffortLevels":["low",3]}]}""");

        // Act
        var capabilities = ClaudeControl.Capabilities(initialize, null);

        // Assert
        capabilities.ShouldNotBeNull();
        var model = capabilities.Models.ShouldHaveSingleItem();
        (model.Value, model.DisplayName).ShouldBe(("opus", "opus"));
        model.EffortLevels.ShouldBe(["low"]);
        capabilities.Effort.ShouldBeNull();
    }

    [Fact(DisplayName = "Não deve anunciar nada quando o Claude Code não respondeu a nenhum dos pedidos")]
    [Trait("Category", "Failed")]
    public void Capabilities_NoAnswers_ShouldReturnNull()
    {
        // Act
        var capabilities = ClaudeControl.Capabilities(null, null);

        // Assert
        capabilities.ShouldBeNull();
    }
}