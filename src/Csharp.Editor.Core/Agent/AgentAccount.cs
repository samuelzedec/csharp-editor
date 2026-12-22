namespace Csharp.Editor.Core.Agent;

/// <summary>
/// Conta do agente na máquina: o comando que abre o Claude Code com ela (<c>claude</c>, ou um script como
/// <c>claude-4tech</c>) e o que o próprio comando informa sobre o login (ADR-0018).
/// </summary>
/// <param name="Organization">Organização da conta; nula numa conta pessoal.</param>
/// <param name="Plan">Plano da assinatura (<c>pro</c>, <c>max</c>, <c>team</c>…), como o comando informa.</param>
public sealed record AgentAccount(string Command, bool IsLoggedIn, string? Organization, string? Plan, string? Email)
{
    /// <summary>Nome do comando, sem pasta: <c>claude-4tech</c>.</summary>
    public string CommandName => Path.GetFileNameWithoutExtension(Command);
}

/// <summary>Encontra as contas do agente instaladas na máquina.</summary>
public interface IAgentAccounts
{
    /// <param name="extraCommands">Comandos que o usuário escolheu, além dos encontrados sozinhos.</param>
    Task<IReadOnlyList<AgentAccount>> FindAsync(IReadOnlyList<string> extraCommands, CancellationToken cancellationToken);
}