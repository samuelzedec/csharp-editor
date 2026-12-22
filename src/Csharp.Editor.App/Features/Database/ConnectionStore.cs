using System.Text.Json.Serialization;

using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Persistence;
using Csharp.Editor.Core.Data;

namespace Csharp.Editor.App.Features.Database;

/// <summary>Conexões salvas. Nunca tem senha: ela fica no cofre do sistema (ADR-0021).</summary>
internal sealed record ConnectionList(int Version, IReadOnlyList<ConnectionProfile> Profiles)
{
    public const int CurrentVersion = 1;

    public static readonly ConnectionList Empty = new(CurrentVersion, []);

    /// <summary>Troca a conexão de mesmo id ou acrescenta no fim.</summary>
    public ConnectionList Save(ConnectionProfile profile) =>
        Profiles.Any(item => item.Id == profile.Id)
            ? this with { Profiles = [.. Profiles.Select(item => item.Id == profile.Id ? profile : item)] }
            : this with { Profiles = [.. Profiles, profile] };

    public ConnectionList Remove(string id) => this with { Profiles = [.. Profiles.Where(item => item.Id != id)] };
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ConnectionList))]
internal sealed partial class ConnectionJsonContext : JsonSerializerContext;

internal interface IConnectionStore
{
    Task<ConnectionList> LoadAsync(CancellationToken cancellationToken);

    Task SaveAsync(ConnectionList list, CancellationToken cancellationToken);
}

/// <summary>Conexões em <c>connections.json</c> no diretório de dados do usuário, com gravação atômica.</summary>
internal sealed class ConnectionStore(JsonFileStore files, AppPaths paths) : IConnectionStore
{
    private string FilePath => Path.Combine(paths.UserDataDirectory, "connections.json");

    public async Task<ConnectionList> LoadAsync(CancellationToken cancellationToken) =>
        await files.ReadAsync(FilePath, ConnectionJsonContext.Default.ConnectionList, cancellationToken) is { Profiles: not null } list
            ? list
            : ConnectionList.Empty;

    public Task SaveAsync(ConnectionList list, CancellationToken cancellationToken) =>
        files.WriteAsync(FilePath, list, ConnectionJsonContext.Default.ConnectionList, cancellationToken);
}