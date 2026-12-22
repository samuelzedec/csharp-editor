using System.Text.Json;

using Csharp.Editor.Core.Agent;

namespace Csharp.Editor.Protocol.Agent;

/// <summary>
/// Traduz uma linha do <c>stream-json</c> em eventos da conversa. O formato pertence ao Claude Code e
/// ganha campos e tipos novos com frequência: o que não é conhecido não gera evento.
/// </summary>
internal static class ClaudeEventMapper
{
    private const int MaxDetailLength = 400;

    private static readonly string[] DetailProperties = ["file_path", "notebook_path", "command", "pattern", "path", "url", "query", "skill", "description", "symbol", "file", "sql", "table", "text"];

    public static IReadOnlyList<AgentEvent> Map(JsonElement message) => message.String("type") switch
    {
        "system" when message.String("subtype") == "init" => SessionStarted(message),
        "stream_event" => StreamEvent(message),
        "assistant" => Assistant(message),
        "user" => ToolResults(message),
        "rate_limit_event" => RateLimit(message),
        "result" => [TurnFinished(message)],
        _ => [],
    };

    private static IReadOnlyList<AgentEvent> SessionStarted(JsonElement message) =>
        message.String("session_id") is { } sessionId
            ? [new AgentSessionStarted(sessionId, message.String("model"), message.String("apiKeySource") is not (null or "none"), message.String("claude_code_version"))]
            : [];

    private static IReadOnlyList<AgentEvent> StreamEvent(JsonElement message)
    {
        if (message.String("parent_tool_use_id") is not null || message.Object("event") is not { } payload)
            return [];

        return payload.String("type") switch
        {
            "content_block_delta" when payload.Object("delta") is { } delta && delta.String("type") == "text_delta" && delta.String("text") is { Length: > 0 } text => [new AgentTextDelta(text)],
            "content_block_start" when payload.Object("content_block")?.String("type") is "thinking" or "redacted_thinking" => [new AgentThinking()],
            _ => [],
        };
    }

    private static List<AgentEvent> Assistant(JsonElement message)
    {
        var parentId = message.String("parent_tool_use_id");
        var events = new List<AgentEvent>();
        foreach (var block in Content(message))
        {
            switch (block.String("type"))
            {
                case "text" when parentId is null && block.String("text") is { Length: > 0 } text:
                    events.Add(new AgentTextCompleted(text));
                    break;
                case "tool_use" when (block.String("id"), block.String("name")) is ({ } id, { } name):
                    var input = block.Object("input") ?? default;
                    events.Add(new AgentToolStarted(new AgentToolCall(id, name, Detail(input), input.String("file_path"), parentId)));
                    break;
            }
        }

        return events;
    }

    private static List<AgentEvent> ToolResults(JsonElement message)
    {
        var events = new List<AgentEvent>();
        foreach (var block in Content(message))
        {
            if (block.String("type") == "tool_result" && block.String("tool_use_id") is { } id)
                events.Add(new AgentToolFinished(id, block.Boolean("is_error"), Text(block)));
        }

        return events;
    }

    private static IReadOnlyList<AgentEvent> RateLimit(JsonElement message)
    {
        if (message.Object("rate_limit_info") is not { } info)
            return [];

        var current = info.String("rateLimitType");
        var windows = info.Object("unifiedWindows");
        AgentLimit? Limit(string name)
        {
            var window = windows?.Object(name);
            if (window?.Number("utilization") is not { } utilization)
                return null;

            var resetsAt = window.Value.Number("resetsAt") ?? (current == name ? info.Number("resetsAt") : null);
            return new AgentLimit(utilization, resetsAt is { } seconds ? DateTimeOffset.FromUnixTimeSeconds((long)seconds) : null);
        }

        return [new AgentUsageChanged(new AgentUsage(info.String("status") == "rejected", Limit("five_hour"), Limit("seven_day")))];
    }

    private static AgentTokens? Tokens(JsonElement message)
    {
        if (message.Object("usage") is not { } usage)
            return null;

        long Count(string name) => (long)(usage.Number(name) ?? 0);
        return new AgentTokens(Count("input_tokens"), Count("cache_read_input_tokens"), Count("cache_creation_input_tokens"), Count("output_tokens"));
    }

    private static AgentTurnFinished TurnFinished(JsonElement message)
    {
        var tokens = Tokens(message);
        if (message.String("terminal_reason")?.StartsWith("aborted", StringComparison.Ordinal) == true)
            return new AgentTurnFinished(AgentTurnOutcome.Interrupted, null, tokens);

        return message.Boolean("is_error") || message.String("subtype") is not "success"
            ? new AgentTurnFinished(AgentTurnOutcome.Failed, message.String("result") ?? message.String("subtype"), tokens)
            : new AgentTurnFinished(AgentTurnOutcome.Completed, null, tokens);
    }

    private static IEnumerable<JsonElement> Content(JsonElement message) =>
        message.Object("message") is { } inner && inner.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array
            ? content.EnumerateArray().Where(block => block.ValueKind == JsonValueKind.Object)
            : [];

    private static string Text(JsonElement block)
    {
        if (!block.TryGetProperty("content", out var content))
            return string.Empty;

        return content.ValueKind switch
        {
            JsonValueKind.String => content.GetString()!,
            JsonValueKind.Array => string.Join('\n', content.EnumerateArray().Where(part => part.ValueKind == JsonValueKind.Object).Select(part => part.String("text")).OfType<string>()),
            _ => string.Empty,
        };
    }

    private static string? Detail(JsonElement input)
    {
        var detail = DetailProperties.Select(name => input.String(name)).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        return detail is { Length: > MaxDetailLength } ? string.Concat(detail.AsSpan(0, MaxDetailLength), "…") : detail;
    }
}