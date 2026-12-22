using System.Diagnostics;
using System.Text.Json.Nodes;

using Csharp.Editor.Core.Agent;

namespace Csharp.Editor.Protocol.Agent;

/// <summary>Monta a linha de comando do Claude Code em modo de conversa contínua (ADR-0015).</summary>
internal static class ClaudeCommand
{
    /// <summary>
    /// Variáveis de uma sessão do Claude Code que tenha aberto a IDE (terminal integrado, por exemplo):
    /// herdadas, fariam a sessão nova se passar por filha daquela.
    /// </summary>
    private static readonly string[] InheritedSessionVariables =
    [
        "CLAUDECODE", "CLAUDE_PID", "CLAUDE_EFFORT", "CLAUDE_CODE_ENTRYPOINT", "CLAUDE_CODE_SESSION_ID", "CLAUDE_CODE_CHILD_SESSION",
        "CLAUDE_CODE_MESSAGING_SOCKET", "CLAUDE_CODE_MESSAGING_TOKEN", "CLAUDE_CODE_EXECPATH", "CLAUDE_CODE_SESSION_ATTENDED",
        "CLAUDE_CODE_STARTER_READS_FOLDER_SETTINGS", "CLAUDE_CODE_CHILD_NOTES_DIR",
    ];

    public static ProcessStartInfo CreateConversation(string executable, ClaudeOptions options, AgentSessionOptions session, string workingDirectory, string pipeName, IReadOnlyList<string> allowedTools, string? resumeSessionId)
    {
        List<string> arguments =
        [
            "-p",
            "--input-format", "stream-json",
            "--output-format", "stream-json",
            "--verbose",
            "--include-partial-messages",
            "--permission-mode", "manual",
            "--permission-prompt-tool", $"mcp__{Mcp.McpServer.Name}__{Mcp.ApprovalTool.ToolName}",
            "--mcp-config", McpConfiguration(options.BridgeCommand, pipeName),
            "--settings", Settings,
        ];

        if (allowedTools.Count > 0)
            arguments.AddRange(["--allowedTools", string.Join(',', allowedTools.Select(tool => $"mcp__{Mcp.McpServer.Name}__{tool}"))]);
        if (options.AdditionalInstructions is { } instructions)
            arguments.AddRange(["--append-system-prompt", instructions]);
        if (session.Model is { } model)
            arguments.AddRange(["--model", model]);
        if (session.Effort is { } effort)
            arguments.AddRange(["--effort", effort]);
        if (resumeSessionId is not null)
            arguments.AddRange(["--resume", resumeSessionId]);

        return Create(executable, workingDirectory, arguments);
    }

    public static ProcessStartInfo CreateAccountStatus(string executable) =>
        Create(executable, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ["auth", "status"]);

    /// <summary>
    /// <c>ask</c> vence qualquer <c>allow</c> do usuário ou do projeto e também o modo de permissão, então
    /// toda gravação de arquivo passa pela revisão da IDE. A regra <c>Edit</c> cobre todas as ferramentas
    /// que gravam arquivo.
    /// </summary>
    private static string Settings { get; } =
        new JsonObject { ["permissions"] = new JsonObject { ["ask"] = new JsonArray("Edit") } }.ToJsonString();

    private static string McpConfiguration(IReadOnlyList<string> bridgeCommand, string pipeName)
    {
        var arguments = new JsonArray();
        foreach (var argument in bridgeCommand.Skip(1).Append(pipeName))
            arguments.Add((JsonNode)argument);

        return new JsonObject
        {
            ["mcpServers"] = new JsonObject
            {
                [Mcp.McpServer.Name] = new JsonObject { ["type"] = "stdio", ["command"] = bridgeCommand[0], ["args"] = arguments },
            },
        }.ToJsonString();
    }

    private static ProcessStartInfo Create(string executable, string workingDirectory, IEnumerable<string> arguments)
    {
        var startInfo = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        foreach (var variable in InheritedSessionVariables)
            startInfo.Environment.Remove(variable);

        return startInfo;
    }
}