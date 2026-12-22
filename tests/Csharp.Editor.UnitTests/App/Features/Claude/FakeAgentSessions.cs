using Csharp.Editor.Core.Agent;

using NSubstitute;

namespace Csharp.Editor.UnitTests.App.Features.Claude;

/// <summary>
/// Fábrica de conversas falsa: devolve o agente dado (o mesmo para todas, ou um novo por conversa) e guarda
/// como cada uma foi pedida.
/// </summary>
internal sealed class FakeAgentSessions(Func<IAgentSession> next) : IAgentSessionFactory
{
    public FakeAgentSessions(IAgentSession session)
        : this(() => session)
    {
    }

    public List<AgentSessionOptions> Created { get; } = [];

    public List<IAgentSession> Sessions { get; } = [];

    public IAgentSession Create(AgentSessionOptions options, AgentPermissionHandler handler)
    {
        Created.Add(options);
        var session = next();
        Sessions.Add(session);
        return session;
    }

    /// <summary>Agente falso que inicia e envia sem erro.</summary>
    public static IAgentSession Working()
    {
        var session = Substitute.For<IAgentSession>();
        session.StartAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Csharp.Editor.Core.Common.Result.Success());
        session.SendAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Csharp.Editor.Core.Common.Result.Success());
        session.SetModelAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Csharp.Editor.Core.Common.Result.Success());
        session.SetEffortAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Csharp.Editor.Core.Common.Result.Success());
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