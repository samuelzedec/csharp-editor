namespace Csharp.Editor.Core.Agent;

/// <summary>Quem decide sobre os pedidos do agente (a UI, em uso normal).</summary>
public delegate Task<AgentPermissionDecision> AgentPermissionHandler(AgentPermissionRequest request, CancellationToken cancellationToken);

/// <summary>Como abrir uma conversa: com que conta, modelo e esforço.</summary>
/// <param name="Command">Comando da conta (<see cref="AgentAccount.Command"/>); nulo procura o <c>claude</c> instalado.</param>
/// <param name="Model">Modelo; nulo usa o padrão da conta.</param>
/// <param name="Effort">Nível de esforço (<c>low</c> a <c>max</c>); nulo usa o padrão da conta.</param>
public sealed record AgentSessionOptions(string? Command, string? Model = null, string? Effort = null);

/// <summary>
/// Cria conversas independentes, cada uma com o seu processo e o seu canal de aprovação: várias podem
/// correr ao mesmo tempo (ADR-0017).
/// </summary>
public interface IAgentSessionFactory
{
    IAgentSession Create(AgentSessionOptions options, AgentPermissionHandler handler);
}