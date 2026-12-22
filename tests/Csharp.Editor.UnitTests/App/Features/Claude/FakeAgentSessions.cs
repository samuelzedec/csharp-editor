using Csharp.Editor.Core.Agent;

using NSubstitute;

namespace Csharp.Editor.UnitTests.App.Features.Claude;

/// <summary>Fábrica de conversas que devolve sempre o mesmo agente falso e guarda como cada uma foi pedida.</summary>
internal sealed class FakeAgentSessions(IAgentSession session) : IAgentSessionFactory
{
    public List<AgentSessionOptions> Created { get; } = [];

    public AgentPermissionHandler? Handler { get; private set; }

    public IAgentSession Create(AgentSessionOptions options, AgentPermissionHandler handler)
    {
        Created.Add(options);
        Handler = handler;
        return session;
    }
}

/// <summary>Contas fixas, sem rodar comando nenhum.</summary>
internal sealed class FakeAgentAccounts : IAgentAccounts
{
    public List<AgentAccount> Accounts { get; } = [];

    public List<IReadOnlyList<string>> Searches { get; } = [];

    public Task<IReadOnlyList<AgentAccount>> FindAsync(IReadOnlyList<string> extraCommands, CancellationToken cancellationToken)
    {
        Searches.Add(extraCommands);
        return Task.FromResult<IReadOnlyList<AgentAccount>>([.. Accounts]);
    }

    public static AgentAccount Personal => new("/bin/claude", IsLoggedIn: true, Organization: null, Plan: "pro", Email: "pessoa@exemplo.com");

    public static AgentAccount Work => new("/bin/claude-trabalho", IsLoggedIn: true, Organization: "Empresa", Plan: "team", Email: "pessoa@empresa.com");
}