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

    [Fact(DisplayName = "Deve ler a ocupação do contexto só com o que está na janela, do maior para o menor")]
    [Trait("Category", "Success")]
    public void Context_Categories_ShouldKeepUsedParts()
    {
        // Arrange
        var body = Json("""
            {"totalTokens":28869,"maxTokens":400000,"autoCompactThreshold":367000,"isAutoCompactEnabled":true,"categories":[
              {"id":"system_prompt","name":"System prompt","tokens":3578,"kind":"used"},
              {"id":"system_tools_deferred","name":"System tools (deferred)","tokens":14293,"isDeferred":true,"kind":"deferred"},
              {"id":"messages","name":"Messages","tokens":4468,"kind":"used"},
              {"id":"skills","name":"Skills","tokens":0,"kind":"used"},
              {"id":"autocompact_buffer","name":"Autocompact buffer","tokens":33000,"kind":"buffer"},
              {"id":"free_space","name":"Free space","tokens":338131,"kind":"free"}]}
            """);

        // Act
        var context = ClaudeControl.Context(body);

        // Assert
        context.ShouldNotBeNull();
        (context.UsedTokens, context.MaxTokens, context.AutoCompactAt).ShouldBe((28869L, 400000L, (long?)367000));
        context.Parts.Select(part => part.Id).ShouldBe(["messages", "system_prompt"]);
        context.Fraction.ShouldBe(28869d / 400000, 0.0001);
    }

    [Fact(DisplayName = "Não deve indicar onde compacta quando a compactação automática está desligada")]
    [Trait("Category", "Success")]
    public void Context_AutoCompactDisabled_ShouldHaveNoThreshold()
    {
        // Act
        var context = ClaudeControl.Context(Json("""{"totalTokens":10,"maxTokens":100,"autoCompactThreshold":90,"isAutoCompactEnabled":false}"""));

        // Assert
        context.ShouldNotBeNull();
        context.AutoCompactAt.ShouldBeNull();
        context.Parts.ShouldBeEmpty();
    }

    [Theory(DisplayName = "Não deve mostrar ocupação sem o total e o tamanho da janela")]
    [Trait("Category", "Failed")]
    [InlineData("""{"maxTokens":400000}""")]
    [InlineData("""{"totalTokens":10}""")]
    [InlineData("""{"totalTokens":10,"maxTokens":0}""")]
    [InlineData("""{"totalTokens":"10","maxTokens":"400000"}""")]
    public void Context_Incomplete_ShouldReturnNull(string body)
    {
        // Act
        var context = ClaudeControl.Context(Json(body));

        // Assert
        context.ShouldBeNull();
    }
}