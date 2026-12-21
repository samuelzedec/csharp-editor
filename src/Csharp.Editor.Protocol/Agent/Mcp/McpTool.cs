using System.Text.Json;

namespace Csharp.Editor.Protocol.Agent.Mcp;

/// <summary>Ferramenta que a IDE oferece ao agente.</summary>
public interface IMcpTool
{
    string Name { get; }

    /// <summary>Texto que o modelo lê para decidir quando usar a ferramenta.</summary>
    string Description { get; }

    /// <summary>JSON Schema dos argumentos.</summary>
    string InputSchema { get; }

    /// <summary>Só lê: o agente usa sem pedir aprovação.</summary>
    bool IsReadOnly { get; }

    Task<McpToolResult> CallAsync(JsonElement arguments, CancellationToken cancellationToken);
}

public readonly record struct McpToolResult(string Text, bool IsError = false);