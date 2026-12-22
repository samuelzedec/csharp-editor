using System.Text.Json;
using System.Text.Json.Nodes;

using Csharp.Editor.Core.Agent;

namespace Csharp.Editor.Protocol.Agent.Mcp;

/// <summary>
/// Ferramenta indicada em <c>--permission-prompt-tool</c>: o Claude Code chama antes de cada ação que
/// precisa de aprovação e espera a resposta pelo tempo que for.
/// </summary>
public sealed class ApprovalTool : IMcpTool
{
    public const string ToolName = "approve";

    /// <summary>A consulta a banco do Claude, que ganha um cartão próprio com o SQL.</summary>
    public const string QueryTool = $"mcp__{McpServer.Name}__db_query";

    public AgentPermissionHandler? Handler { get; set; }

    public string Name => ToolName;

    public string Description => "Uso interno da IDE: pede ao usuário a aprovação de uma ação.";

    public string InputSchema => """{"type":"object","properties":{"tool_name":{"type":"string"},"input":{"type":"object"},"tool_use_id":{"type":"string"}},"required":["tool_name","input"]}""";

    public bool IsReadOnly => false;

    public async Task<McpToolResult> CallAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        if (arguments.String("tool_name") is not { } toolName || arguments.Object("input") is not { } input)
            return new McpToolResult(Deny("Pedido de aprovação inválido."));

        if (Handler is not { } handler)
            return new McpToolResult(Deny("A IDE não está pronta para aprovar ações."));

        var decision = await handler(ToRequest(toolName, arguments.String("tool_use_id") ?? string.Empty, input), cancellationToken).ConfigureAwait(false);
        return new McpToolResult(decision switch
        {
            AgentPermissionDecision.Deny deny => Deny(deny.Reason),
            AgentPermissionDecision.Answer answer => Allow(WithAnswers(input, answer.Answers)),
            _ => Allow(JsonNode.Parse(input.GetRawText())!),
        });
    }

    internal static AgentPermissionRequest ToRequest(string toolName, string id, JsonElement input) => toolName switch
    {
        "Edit" when (input.String("file_path"), input.String("old_string"), input.String("new_string")) is ({ } path, { } oldText, { } newText) =>
            new AgentEditRequest(id, toolName, path, oldText, newText, input.Boolean("replace_all")),
        "Write" when (input.String("file_path"), input.String("content")) is ({ } path, { } content) =>
            new AgentWriteRequest(id, toolName, path, content),
        "Bash" or "PowerShell" when input.String("command") is { } command =>
            new AgentCommandRequest(id, toolName, command, input.String("description")),
        "AskUserQuestion" when Questions(input) is { Count: > 0 } questions => new AgentQuestionRequest(id, toolName, questions),
        "ExitPlanMode" when input.String("plan") is { } plan => new AgentPlanRequest(id, toolName, plan),
        QueryTool when (input.String("connection"), input.String("sql")) is ({ } connection, { } sql) => new AgentQueryRequest(id, toolName, connection, sql),
        _ => new AgentToolRequest(id, toolName, input.GetRawText()),
    };

    private static List<AgentQuestion> Questions(JsonElement input) =>
    [
        .. Items(input, "questions").Where(question => question.String("question") is not null).Select(question => new AgentQuestion(
            question.String("question")!,
            question.String("header"),
            [.. Items(question, "options").Where(option => option.String("label") is not null).Select(option => new AgentQuestionOption(option.String("label")!, option.String("description")))],
            question.Boolean("multiSelect"))),
    ];

    private static IEnumerable<JsonElement> Items(JsonElement element, string name) =>
        element.TryGetProperty(name, out var items) && items.ValueKind == JsonValueKind.Array ? items.EnumerateArray() : [];

    private static JsonNode WithAnswers(JsonElement input, IReadOnlyDictionary<string, string> answers)
    {
        var updated = JsonNode.Parse(input.GetRawText())!;
        var values = new JsonObject();
        foreach (var (question, answer) in answers)
            values[question] = answer;

        updated["answers"] = values;
        return updated;
    }

    private static string Allow(JsonNode input) => new JsonObject { ["behavior"] = "allow", ["updatedInput"] = input }.ToJsonString();

    private static string Deny(string reason) => new JsonObject { ["behavior"] = "deny", ["message"] = reason }.ToJsonString();
}