using System.Text.Json.Serialization;

using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Persistence;

namespace Csharp.Editor.App.Features.Welcome;

/// <summary>Solução (ou pasta) aberta recentemente. <see cref="Path"/> é o que o usuário abriu.</summary>
internal sealed record RecentSolution(string Path, string Name, DateTimeOffset LastOpened);

internal sealed record RecentSolutionList(IReadOnlyList<RecentSolution> Items)
{
    public const int MaxItems = 20;

    public static readonly RecentSolutionList Empty = new([]);

    /// <summary>Coloca o caminho no topo (atualizando a data), sem duplicar, mantendo no máximo <see cref="MaxItems"/>.</summary>
    public RecentSolutionList Touch(string path, string name, DateTimeOffset now) =>
        new([new RecentSolution(path, name, now), .. Items.Where(item => !SamePath(item.Path, path)).Take(MaxItems - 1)]);

    public RecentSolutionList Remove(string path) => new([.. Items.Where(item => !SamePath(item.Path, path))]);

    private static bool SamePath(string a, string b) =>
        string.Equals(System.IO.Path.TrimEndingDirectorySeparator(a), System.IO.Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RecentSolutionList))]
internal sealed partial class RecentSolutionsJsonContext : JsonSerializerContext;

internal interface IRecentSolutionsStore
{
    Task<RecentSolutionList> LoadAsync(CancellationToken cancellationToken);
    Task SaveAsync(RecentSolutionList list, CancellationToken cancellationToken);
}

/// <summary>Recentes em <c>recent.json</c> no diretório de dados do usuário, com gravação atômica.</summary>
internal sealed class RecentSolutionsStore(JsonFileStore files, AppPaths paths) : IRecentSolutionsStore
{
    private string FilePath => System.IO.Path.Combine(paths.UserDataDirectory, "recent.json");

    public async Task<RecentSolutionList> LoadAsync(CancellationToken cancellationToken)
    {
        var list = await files.ReadAsync(FilePath, RecentSolutionsJsonContext.Default.RecentSolutionList, cancellationToken);
        return list is null ? RecentSolutionList.Empty : new RecentSolutionList([.. list.Items.Take(RecentSolutionList.MaxItems)]);
    }

    public Task SaveAsync(RecentSolutionList list, CancellationToken cancellationToken) =>
        files.WriteAsync(FilePath, list, RecentSolutionsJsonContext.Default.RecentSolutionList, cancellationToken);
}