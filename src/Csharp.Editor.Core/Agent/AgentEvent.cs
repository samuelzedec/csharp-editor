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

/// <param name="Tokens">Tokens que a resposta leu e escreveu, quando o agente informa.</param>
public sealed record AgentTurnFinished(AgentTurnOutcome Outcome, string? Message, AgentTokens? Tokens = null) : AgentEvent;

/// <summary>Quanto da janela de contexto a conversa ocupa agora. Chega ao abrir o processo e depois de cada resposta.</summary>
public sealed record AgentContextChanged(AgentContext Context) : AgentEvent;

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

/// <summary>Uso dos limites do plano: a janela de 5 horas e a semanal, quando o agente informa cada uma.</summary>
/// <param name="IsBlocked">Algum limite foi atingido e o agente não responde até renovar.</param>
public sealed record AgentUsage(bool IsBlocked, AgentLimit? Session, AgentLimit? Weekly);

/// <summary>Uma janela de limite do plano.</summary>
/// <param name="Utilization">Quanto já foi usado, de 0 a 1.</param>
public sealed record AgentLimit(double Utilization, DateTimeOffset? ResetsAt);

/// <summary>Tokens de uma resposta.</summary>
/// <param name="Input">Lidos sem cache.</param>
/// <param name="CacheRead">Lidos do cache.</param>
/// <param name="CacheWrite">Lidos e gravados no cache.</param>
public sealed record AgentTokens(long Input, long CacheRead, long CacheWrite, long Output)
{
    public long Read => Input + CacheRead + CacheWrite;
}

/// <summary>Ocupação da janela de contexto.</summary>
/// <param name="AutoCompactAt">Onde o agente resume a conversa sozinho; nulo se a compactação automática estiver desligada.</param>
/// <param name="Parts">O que ocupa a janela, do maior para o menor.</param>
public sealed record AgentContext(long UsedTokens, long MaxTokens, long? AutoCompactAt, IReadOnlyList<AgentContextPart> Parts)
{
    public double Fraction => MaxTokens > 0 ? Math.Clamp((double)UsedTokens / MaxTokens, 0, 1) : 0;
}

/// <summary>Uma parte da janela de contexto (mensagens, ferramentas, prompt do sistema).</summary>
/// <param name="Id">Identificador do agente (<c>messages</c>, <c>system_tools</c>).</param>
/// <param name="Name">Nome que o agente dá, para quando o id não for conhecido.</param>
public sealed record AgentContextPart(string Id, string Name, long Tokens);