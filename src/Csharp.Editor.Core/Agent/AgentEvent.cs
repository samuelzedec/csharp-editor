namespace Csharp.Editor.Core.Agent;

/// <summary>Acontecimento de uma conversa com o agente, já traduzido do protocolo dele.</summary>
public abstract record AgentEvent;

/// <summary>O agente iniciou (ou retomou) a conversa.</summary>
public sealed record AgentSessionStarted(string SessionId, string? Model, bool UsesApiKey, string? Version) : AgentEvent;

/// <summary>Pedaço de texto da resposta em andamento.</summary>
public sealed record AgentTextDelta(string Text) : AgentEvent;

/// <summary>Bloco de texto completo: substitui os pedaços recebidos até aqui.</summary>
public sealed record AgentTextCompleted(string Text) : AgentEvent;

/// <summary>O agente está raciocinando, sem texto para mostrar.</summary>
public sealed record AgentThinking : AgentEvent;

public sealed record AgentToolStarted(AgentToolCall Call) : AgentEvent;

public sealed record AgentToolFinished(string ToolUseId, bool IsError, string Output) : AgentEvent;

public sealed record AgentUsageChanged(AgentUsage Usage) : AgentEvent;

/// <summary>
/// O que o agente oferece na conta da conversa (modelos e níveis de esforço) e o que está valendo agora.
/// Chega logo depois que o processo abre.
/// </summary>
/// <param name="Model">Modelo em uso, já resolvido (<c>claude-sonnet-5-6</c>).</param>
/// <param name="Effort">Nível de esforço em uso.</param>
public sealed record AgentCapabilities(IReadOnlyList<AgentModel> Models, string? Model, string? Effort) : AgentEvent;

public sealed record AgentTurnFinished(AgentTurnOutcome Outcome, string? Message) : AgentEvent;

/// <summary>O processo do agente terminou sem ter sido pedido.</summary>
public sealed record AgentProcessExited(int? ExitCode, string? Detail) : AgentEvent;

public enum AgentTurnOutcome
{
    Completed,
    Interrupted,
    Failed,
}

/// <summary>
/// Uso de uma ferramenta pelo agente. <see cref="Detail"/> é o que identifica a ação para quem lê
/// (arquivo, comando, termo de busca).
/// </summary>
public sealed record AgentToolCall(string Id, string Name, string? Detail, string? FilePath, string? ParentId);

/// <summary>Modelo que o agente aceita, com os níveis de esforço que ele suporta (vazio: não tem esforço).</summary>
/// <param name="Value">O que se passa para escolher o modelo (<c>sonnet</c>, <c>default</c>).</param>
public sealed record AgentModel(string Value, string DisplayName, string? Description, IReadOnlyList<string> EffortLevels);

/// <summary>Consumo da janela de uso do plano, de 0 a 1.</summary>
public sealed record AgentUsage(bool IsBlocked, double? Utilization, DateTimeOffset? ResetsAt);