using System.Text.Json.Serialization;

using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Persistence;

namespace Csharp.Editor.App.Features.Explorer;

/// <summary>Estado do explorer persistido entre execuções em <c>explorer-state.json</c>.</summary>
internal sealed record ExplorerState(ExplorerMode Mode)
{
    public static readonly ExplorerState Default = new(ExplorerMode.Solution);
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ExplorerState))]
internal sealed partial class ExplorerStateJsonContext : JsonSerializerContext;

internal interface IExplorerStateStore
{
    Task<ExplorerState> LoadAsync(CancellationToken cancellationToken);
    Task SaveAsync(ExplorerState state, CancellationToken cancellationToken);
}

internal sealed class ExplorerStateStore(JsonFileStore files, AppPaths paths) : IExplorerStateStore
{
    private string FilePath => Path.Combine(paths.UserDataDirectory, "explorer-state.json");

    public async Task<ExplorerState> LoadAsync(CancellationToken cancellationToken) =>
        await files.ReadAsync(FilePath, ExplorerStateJsonContext.Default.ExplorerState, cancellationToken) ?? ExplorerState.Default;

    public Task SaveAsync(ExplorerState state, CancellationToken cancellationToken) =>
        files.WriteAsync(FilePath, state, ExplorerStateJsonContext.Default.ExplorerState, cancellationToken);
}