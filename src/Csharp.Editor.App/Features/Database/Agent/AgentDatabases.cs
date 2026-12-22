using System.Text.Json;

using Csharp.Editor.App.Features.Claude;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Data;
using Csharp.Editor.Protocol.Data;

namespace Csharp.Editor.App.Features.Database.Agent;

/// <summary>Uma conexão como o Claude a vê: só as que ele pode ver, e nunca host, usuário ou senha.</summary>
internal sealed record AgentConnection(ConnectionProfile Profile, OpenConnection? Open)
{
    public string Name => Profile.Name;

    public string Schema => Profile.DefaultSchema ?? Open?.CurrentSchema ?? string.Empty;
}

/// <summary>
/// As conexões do painel vistas pelas ferramentas <c>db_*</c> (ADR-0024). A árvore vive na UI thread: cada pedido
/// tira uma foto dela por lá. Nenhuma ferramenta conecta nem pede senha: o Claude só usa o que já está aberto.
/// </summary>
internal sealed class AgentDatabases(DatabaseViewModel database, IUiDispatcher ui)
{
    public IDataClient Client => database.Client;

    /// <summary>Na UI thread.</summary>
    public IReadOnlyList<AgentConnection> Snapshot() =>
    [
        .. database.Profiles
            .Where(profile => profile.Claude != ClaudeAccess.None)
            .Select(profile => new AgentConnection(profile, database.ConnectionOf(profile.Id))),
    ];

    public async Task<IReadOnlyList<AgentConnection>> ConnectionsAsync(CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<IReadOnlyList<AgentConnection>>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
        ui.Post(() =>
        {
            try
            {
                completion.TrySetResult(Snapshot());
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
            }
        });
        return await completion.Task.ConfigureAwait(false);
    }

    /// <summary>A conexão aberta pelo nome, ou o motivo de não poder usá-la, em texto para o Claude.</summary>
    public async Task<(AgentConnection? Connection, string? Problem)> FindAsync(JsonElement arguments, bool needsData, CancellationToken cancellationToken)
    {
        if (AgentArguments.String(arguments, "connection") is not { Length: > 0 } name)
            return (null, "Informe a conexão pelo nome (veja db_connections).");

        var connections = await ConnectionsAsync(cancellationToken).ConfigureAwait(false);
        return Check(connections, name, needsData);
    }

    /// <summary>Para o cartão de aprovação de <c>db_query</c>, já na UI thread.</summary>
    public DatabaseQueryCheck QueryCheck(string name) => Check(Snapshot(), name, needsData: true) switch
    {
        ({ } connection, null) => new DatabaseQueryCheck(connection.Name, null),
        (_, var problem) => new DatabaseQueryCheck(name, problem),
    };

    internal static (AgentConnection? Connection, string? Problem) Check(IReadOnlyList<AgentConnection> connections, string name, bool needsData)
    {
        var found = connections.FirstOrDefault(connection => string.Equals(connection.Name, name, StringComparison.OrdinalIgnoreCase));
        if (found is null)
            return (null, $"Não há conexão \"{name}\" que o Claude possa ver. Conexões: {Names(connections)}.");
        if (found.Open is null)
            return (null, $"A conexão \"{found.Name}\" está fechada. Peça ao usuário para conectar no painel Banco de dados.");
        if (needsData && found.Profile.Claude != ClaudeAccess.StructureAndData)
            return (null, $"A conexão \"{found.Name}\" deixa o Claude ver só a estrutura, não os dados. Para consultar, o usuário precisa mudar a permissão em Editar conexão.");

        return (found, null);
    }

    private static string Names(IReadOnlyList<AgentConnection> connections) =>
        connections.Count == 0 ? "nenhuma" : string.Join(", ", connections.Select(connection => connection.Name));
}

/// <summary>Leitura tolerante dos argumentos das ferramentas: ausente ou de outro tipo vira nulo.</summary>
internal static class AgentArguments
{
    public static string? String(JsonElement arguments, string name) =>
        arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    public static int? Integer(JsonElement arguments, string name) =>
        arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : null;
}