namespace Csharp.Editor.Core.Agent;

/// <summary>Pedido do agente que só segue com a resposta do usuário.</summary>
public abstract record AgentPermissionRequest(string ToolUseId, string ToolName);

/// <summary>Troca de trecho num arquivo existente.</summary>
public sealed record AgentEditRequest(string ToolUseId, string ToolName, string FilePath, string OldText, string NewText, bool ReplaceAll)
    : AgentPermissionRequest(ToolUseId, ToolName);

/// <summary>Arquivo inteiro: criar ou sobrescrever.</summary>
public sealed record AgentWriteRequest(string ToolUseId, string ToolName, string FilePath, string Content)
    : AgentPermissionRequest(ToolUseId, ToolName);

public sealed record AgentCommandRequest(string ToolUseId, string ToolName, string Command, string? Description)
    : AgentPermissionRequest(ToolUseId, ToolName);

public sealed record AgentQuestionRequest(string ToolUseId, string ToolName, IReadOnlyList<AgentQuestion> Questions)
    : AgentPermissionRequest(ToolUseId, ToolName);

public sealed record AgentPlanRequest(string ToolUseId, string ToolName, string Plan)
    : AgentPermissionRequest(ToolUseId, ToolName);

/// <summary>Consulta do Claude a um banco (<c>db_query</c>): o cartão mostra a conexão e o SQL exato (ADR-0022).</summary>
public sealed record AgentQueryRequest(string ToolUseId, string ToolName, string Connection, string Sql)
    : AgentPermissionRequest(ToolUseId, ToolName);

/// <summary>Qualquer outra ferramenta, com a entrada em texto para o usuário conferir.</summary>
public sealed record AgentToolRequest(string ToolUseId, string ToolName, string Input)
    : AgentPermissionRequest(ToolUseId, ToolName);

public sealed record AgentQuestion(string Text, string? Header, IReadOnlyList<AgentQuestionOption> Options, bool AllowsMultiple);

public sealed record AgentQuestionOption(string Label, string? Description);

/// <summary>Resposta do usuário a um <see cref="AgentPermissionRequest"/>.</summary>
public abstract record AgentPermissionDecision
{
    public static readonly AgentPermissionDecision Allowed = new Allow();

    /// <summary>Libera a ação como foi pedida.</summary>
    public sealed record Allow : AgentPermissionDecision;

    /// <summary>Respostas de um <see cref="AgentQuestionRequest"/>, por texto da pergunta.</summary>
    public sealed record Answer(IReadOnlyDictionary<string, string> Answers) : AgentPermissionDecision;

    /// <summary>Recusa; o motivo chega ao agente, que pode tentar de outro jeito.</summary>
    public sealed record Deny(string Reason) : AgentPermissionDecision;
}