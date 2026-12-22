using System.Text.Json;

using Csharp.Editor.Core.Agent;
using Csharp.Editor.Protocol.Agent;

namespace Csharp.Editor.UnitTests.Protocol.Agent;

/// <summary>Linhas no formato gravado do Claude Code 2.1.353 (docs/reports/claude-spike.md).</summary>
public sealed class ClaudeEventMapperTests
{
    private static IReadOnlyList<AgentEvent> Map(string json)
    {
        using var document = JsonDocument.Parse(json);
        return ClaudeEventMapper.Map(document.RootElement);
    }

    [Theory(DisplayName = "Deve distinguir assinatura de chave de API ao iniciar a conversa")]
    [Trait("Category", "Success")]
    [InlineData("none", false)]
    [InlineData("ANTHROPIC_API_KEY", true)]
    public void Map_Init_ShouldReportBillingSource(string source, bool usesApiKey)
    {
        // Act
        var events = Map($$"""{"type":"system","subtype":"init","session_id":"s1","model":"claude-haiku-5-5","apiKeySource":"{{source}}","claude_code_version":"2.1.353"}""");

        // Assert
        events.ShouldBe([new AgentSessionStarted("s1", "claude-haiku-5-5", usesApiKey, "2.1.353")]);
    }

    [Fact(DisplayName = "Deve emitir o texto parcial da resposta")]
    [Trait("Category", "Success")]
    public void Map_TextDelta_ShouldEmitText()
    {
        // Act
        var events = Map("""{"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Um"}},"parent_tool_use_id":null}""");

        // Assert
        events.ShouldBe([new AgentTextDelta("Um")]);
    }

    [Fact(DisplayName = "Não deve misturar o texto de um subagente na resposta principal")]
    [Trait("Category", "Success")]
    public void Map_SubagentText_ShouldBeIgnored()
    {
        // Act
        var delta = Map("""{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"x"}},"parent_tool_use_id":"t1"}""");
        var message = Map("""{"type":"assistant","message":{"content":[{"type":"text","text":"x"}]},"parent_tool_use_id":"t1"}""");

        // Assert
        delta.ShouldBeEmpty();
        message.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve identificar a ferramenta e o arquivo da ação")]
    [Trait("Category", "Success")]
    public void Map_ToolUse_ShouldDescribeCall()
    {
        // Act
        var events = Map("""{"type":"assistant","message":{"content":[{"type":"tool_use","id":"t1","name":"Read","input":{"file_path":"/a/Order.cs"}}]},"parent_tool_use_id":null}""");

        // Assert
        events.ShouldBe([new AgentToolStarted(new AgentToolCall("t1", "Read", "/a/Order.cs", "/a/Order.cs", null))]);
    }

    [Theory(DisplayName = "Deve ler o resultado da ferramenta em texto ou em blocos")]
    [Trait("Category", "Success")]
    [InlineData("\"negado\"", "negado")]
    [InlineData("""[{"type":"text","text":"a"},{"type":"image"},{"type":"text","text":"b"}]""", "a\nb")]
    public void Map_ToolResult_ShouldReadOutput(string content, string expected)
    {
        // Act
        var events = Map($$$"""{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"t1","is_error":true,"content":{{{content}}} }]}}""");

        // Assert
        events.ShouldBe([new AgentToolFinished("t1", IsError: true, expected)]);
    }

    [Theory(DisplayName = "Deve classificar o fim do turno")]
    [Trait("Category", "Success")]
    [InlineData("""{"type":"result","subtype":"success","is_error":false,"result":"ok","terminal_reason":"completed"}""", AgentTurnOutcome.Completed, null)]
    [InlineData("""{"type":"result","subtype":"error_during_execution","is_error":true,"terminal_reason":"aborted_streaming"}""", AgentTurnOutcome.Interrupted, null)]
    [InlineData("""{"type":"result","subtype":"success","is_error":true,"result":"Invalid API key","terminal_reason":"api_error"}""", AgentTurnOutcome.Failed, "Invalid API key")]
    public void Map_Result_ShouldClassifyOutcome(string json, AgentTurnOutcome outcome, string? message)
    {
        // Act
        var events = Map(json);

        // Assert
        events.ShouldBe([new AgentTurnFinished(outcome, message)]);
    }

    [Fact(DisplayName = "Deve informar o uso das janelas de 5 horas e semanal do plano")]
    [Trait("Category", "Success")]
    public void Map_RateLimit_ShouldReportBothWindows()
    {
        // Act
        var events = Map("""{"type":"rate_limit_event","rate_limit_info":{"status":"allowed","resetsAt":1797879000,"rateLimitType":"five_hour","unifiedWindows":{"five_hour":{"utilization":0.21},"seven_day":{"utilization":0.4,"resetsAt":1798300000}}}}""");

        // Assert
        events.ShouldBe([new AgentUsageChanged(new AgentUsage(
            false,
            new AgentLimit(0.21, DateTimeOffset.FromUnixTimeSeconds(1797879000)),
            new AgentLimit(0.4, DateTimeOffset.FromUnixTimeSeconds(1798300000))))]);
    }

    [Fact(DisplayName = "Deve marcar o bloqueio mesmo sem o uso de cada janela")]
    [Trait("Category", "Failed")]
    public void Map_RateLimit_RejectedWithoutWindows_ShouldBlock()
    {
        // Act
        var events = Map("""{"type":"rate_limit_event","rate_limit_info":{"status":"rejected","rateLimitType":"seven_day"}}""");

        // Assert
        events.ShouldBe([new AgentUsageChanged(new AgentUsage(true, null, null))]);
    }

    [Fact(DisplayName = "Deve trazer os tokens lidos e escritos na resposta")]
    [Trait("Category", "Success")]
    public void Map_ResultWithUsage_ShouldReportTokens()
    {
        // Act
        var events = Map("""{"type":"result","subtype":"success","is_error":false,"terminal_reason":"completed","usage":{"input_tokens":2,"cache_creation_input_tokens":19070,"cache_read_input_tokens":9626,"output_tokens":412}}""");

        // Assert
        var finished = events.ShouldHaveSingleItem().ShouldBeOfType<AgentTurnFinished>();
        finished.Tokens.ShouldBe(new AgentTokens(2, 9626, 19070, 412));
        finished.Tokens!.Read.ShouldBe(28698);
    }

    [Theory(DisplayName = "Deve ignorar mensagens desconhecidas ou malformadas")]
    [Trait("Category", "Failed")]
    [InlineData("""{"type":"novidade","x":1}""")]
    [InlineData("""{"type":"assistant","message":"texto"}""")]
    [InlineData("""{"type":7}""")]
    [InlineData("[]")]
    public void Map_Unknown_ShouldReturnNothing(string json) => Map(json).ShouldBeEmpty();
}