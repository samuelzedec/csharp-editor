using System.Text.Json;

using Csharp.Editor.Protocol.Agent;

namespace Csharp.Editor.UnitTests.Protocol.Agent;

public sealed class ClaudeCommandTests
{
    private static readonly ClaudeOptions Options = new() { LogsDirectory = "logs", BridgeCommand = ["/app/ide", "--mcp-bridge"] };

    private static string After(IList<string> arguments, string flag) => arguments[arguments.IndexOf(flag) + 1];

    [Fact(DisplayName = "Deve exigir a revisão da IDE para toda gravação de arquivo")]
    [Trait("Category", "Success")]
    public void CreateConversation_Settings_ShouldAskBeforeEdits()
    {
        // Act
        var arguments = ClaudeCommand.CreateConversation("claude", Options, "/repo", "pipe", [], null).ArgumentList;

        // Assert
        After(arguments, "--settings").ShouldBe("""{"permissions":{"ask":["Edit"]}}""");
        After(arguments, "--permission-prompt-tool").ShouldBe("mcp__csharp-editor__approve");
        After(arguments, "--permission-mode").ShouldBe("manual");
        arguments.ShouldNotContain("--resume");
    }

    [Fact(DisplayName = "Deve apontar o servidor MCP para a ponte com o nome do pipe")]
    [Trait("Category", "Success")]
    public void CreateConversation_McpConfig_ShouldRunBridge()
    {
        // Act
        var arguments = ClaudeCommand.CreateConversation("claude", Options, "/repo", "pipe-1", ["diagnostics"], "sessao").ArgumentList;

        // Assert
        using var config = JsonDocument.Parse(After(arguments, "--mcp-config"));
        var server = config.RootElement.GetProperty("mcpServers").GetProperty("csharp-editor");
        server.GetProperty("command").GetString().ShouldBe("/app/ide");
        server.GetProperty("args").EnumerateArray().Select(item => item.GetString()).ShouldBe(["--mcp-bridge", "pipe-1"]);
        After(arguments, "--allowedTools").ShouldBe("mcp__csharp-editor__diagnostics");
        After(arguments, "--resume").ShouldBe("sessao");
    }
}