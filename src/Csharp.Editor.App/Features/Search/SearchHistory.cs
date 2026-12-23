using System.Text.Json.Serialization;

using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Persistence;

namespace Csharp.Editor.App.Features.Search;

/// <summary>Comandos usados na palette e arquivos abertos por solução, do mais recente ao mais antigo.</summary>
internal sealed record SearchHistory(IReadOnlyList<string> Commands, IReadOnlyDictionary<string, IReadOnlyList<string>> Files)
{
    public const int MaxCommands = 10;
    public const int MaxFiles = 50;

    public static readonly SearchHistory Empty = new([], new Dictionary<string, IReadOnlyList<string>>());

    public SearchHistory WithCommand(string commandId) =>
        this with { Commands = [commandId, .. Commands.Where(id => id != commandId).Take(MaxCommands - 1)] };

    public SearchHistory WithFile(string solution, string path)
    {
        var files = new Dictionary<string, IReadOnlyList<string>>(Files, StringComparer.Ordinal)
        {
            [solution] = [path, .. FilesOf(solution).Where(file => !string.Equals(file, path, StringComparison.OrdinalIgnoreCase)).Take(MaxFiles - 1)],
        };
        return this with { Files = files };
    }

    public IReadOnlyList<string> FilesOf(string solution) => Files.TryGetValue(solution, out var files) ? files : [];
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SearchHistory))]
internal sealed partial class SearchHistoryJsonContext : JsonSerializerContext;

internal interface ISearchHistoryStore
{
    Task<SearchHistory> LoadAsync(CancellationToken cancellationToken);

    Task SaveAsync(SearchHistory history, CancellationToken cancellationToken);
}

/// <summary>Histórico em <c>search-history.json</c> no diretório de dados do usuário.</summary>
internal sealed class SearchHistoryStore(JsonFileStore files, AppPaths paths) : ISearchHistoryStore
{
    private string FilePath => Path.Combine(paths.UserDataDirectory, "search-history.json");

    public async Task<SearchHistory> LoadAsync(CancellationToken cancellationToken) =>
        await files.ReadAsync(FilePath, SearchHistoryJsonContext.Default.SearchHistory, cancellationToken) ?? SearchHistory.Empty;

    public Task SaveAsync(SearchHistory history, CancellationToken cancellationToken) =>
        files.WriteAsync(FilePath, history, SearchHistoryJsonContext.Default.SearchHistory, cancellationToken);
}

/// <summary>Histórico só em memória (testes e uso sem diretório de dados).</summary>
internal sealed class InMemorySearchHistoryStore : ISearchHistoryStore
{
    public SearchHistory Saved { get; private set; } = SearchHistory.Empty;

    public Task<SearchHistory> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Saved);

    public Task SaveAsync(SearchHistory history, CancellationToken cancellationToken)
    {
        Saved = history;
        return Task.CompletedTask;
    }
}