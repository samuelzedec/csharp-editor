using System.Buffers;
using System.Text.Json;

using Csharp.Editor.Core.Agent;

namespace Csharp.Editor.Protocol.Agent;

/// <summary>
/// Mensagens de controle do <c>stream-json</c> (ADR-0017): pedidos da IDE ao processo já aberto e as respostas
/// dele, ligadas pelo <c>request_id</c>. O formato não é documentado; o que não for reconhecido vira "sem
/// resposta", e a conversa segue.
/// </summary>
internal static class ClaudeControl
{
    public const string Initialize = "initialize";
    public const string GetSettings = "get_settings";
    public const string SetModel = "set_model";
    public const string ApplyFlagSettings = "apply_flag_settings";
    public const string GetContextUsage = "get_context_usage";

    private static readonly string[] OutsideContext = ["free", "buffer", "deferred"];

    public static byte[] Request(string requestId, string subtype, Action<Utf8JsonWriter>? body = null)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "control_request");
            writer.WriteString("request_id", requestId);
            writer.WriteStartObject("request");
            writer.WriteString("subtype", subtype);
            body?.Invoke(writer);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    public static byte[] SetModelRequest(string requestId, string model) =>
        Request(requestId, SetModel, writer => writer.WriteString("model", model));

    /// <summary><c>set_effort</c> não existe: o esforço muda pela configuração aplicada à sessão.</summary>
    public static byte[] SetEffortRequest(string requestId, string effort) =>
        Request(requestId, ApplyFlagSettings, writer =>
        {
            writer.WriteStartObject("settings");
            writer.WriteString("effortLevel", effort);
            writer.WriteEndObject();
        });

    /// <summary>Resposta a um pedido da IDE: o id e, no sucesso, o conteúdo; no erro, a mensagem.</summary>
    public static ControlResponse? Response(JsonElement message)
    {
        if (message.String("type") != "control_response" || message.Object("response") is not { } response || response.String("request_id") is not { } requestId)
            return null;

        return response.String("subtype") == "success"
            ? new ControlResponse(requestId, response.Object("response")?.Clone(), null)
            : new ControlResponse(requestId, null, response.String("error") ?? "O Claude Code recusou o pedido.");
    }

    /// <summary>Modelos do <c>initialize</c> e o que vale agora, do <c>get_settings</c>.</summary>
    public static AgentCapabilities? Capabilities(JsonElement? initialize, JsonElement? settings)
    {
        List<AgentModel> models = [];
        if (initialize is { } init && init.TryGetProperty("models", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || item.String("value") is not { } value)
                    continue;

                var levels = item.TryGetProperty("supportsEffort", out var supports) && supports.ValueKind == JsonValueKind.True
                    && item.TryGetProperty("supportedEffortLevels", out var effort) && effort.ValueKind == JsonValueKind.Array
                        ? effort.EnumerateArray().Where(level => level.ValueKind == JsonValueKind.String).Select(level => level.GetString()!).ToList()
                        : [];
                models.Add(new AgentModel(value, item.String("displayName") ?? value, item.String("description"), levels));
            }
        }

        var applied = settings?.Object("applied");
        if (models.Count == 0 && applied is null)
            return null;

        return new AgentCapabilities(models, applied?.String("model"), applied?.String("effort"));
    }

    /// <summary>
    /// Ocupação da janela, do <c>get_context_usage</c>. Entram só as partes que estão de fato na janela:
    /// espaço livre, reserva da compactação e ferramentas adiadas ficam de fora.
    /// </summary>
    public static AgentContext? Context(JsonElement? body)
    {
        if (body is not { } usage || usage.Number("totalTokens") is not { } used || usage.Number("maxTokens") is not { } max || max <= 0)
            return null;

        List<AgentContextPart> parts = [];
        if (usage.TryGetProperty("categories", out var categories) && categories.ValueKind == JsonValueKind.Array)
        {
            foreach (var category in categories.EnumerateArray())
            {
                if (category.ValueKind != JsonValueKind.Object || category.String("id") is not { } id || category.Number("tokens") is not ({ } tokens and > 0)
                    || OutsideContext.Contains(category.String("kind")) || category.Boolean("isDeferred"))
                    continue;

                parts.Add(new AgentContextPart(id, category.String("name") ?? id, (long)tokens));
            }
        }

        var autoCompact = usage.TryGetProperty("isAutoCompactEnabled", out var enabled) && enabled.ValueKind == JsonValueKind.False
            ? null
            : usage.Number("autoCompactThreshold");
        return new AgentContext((long)used, (long)max, autoCompact is { } at ? (long)at : null, [.. parts.OrderByDescending(part => part.Tokens)]);
    }
}

internal sealed record ControlResponse(string RequestId, JsonElement? Body, string? Error);