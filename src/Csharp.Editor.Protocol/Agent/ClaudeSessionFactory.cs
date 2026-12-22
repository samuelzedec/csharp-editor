using Csharp.Editor.Core.Agent;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.Protocol.Agent;

/// <summary>
/// Cada conversa ganha um servidor MCP próprio, com o seu pipe e a sua ferramenta de aprovação; as
/// ferramentas de leitura do código são as mesmas para todas (ADR-0017).
/// </summary>
public sealed class ClaudeSessionFactory(ClaudeOptions options, IEnumerable<Mcp.IMcpTool> sharedTools, ILoggerFactory loggerFactory) : IAgentSessionFactory
{
    private readonly Mcp.IMcpTool[] _sharedTools = [.. sharedTools];

    public IAgentSession Create(AgentSessionOptions session, AgentPermissionHandler handler)
    {
        var server = new Mcp.McpServer([new Mcp.ApprovalTool { Handler = handler }, .. _sharedTools], loggerFactory);
        return new ClaudeSession(options, session, server, loggerFactory, owned: server);
    }
}