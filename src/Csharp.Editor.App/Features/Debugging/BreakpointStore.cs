using System.Text.Json.Serialization;

using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Persistence;

namespace Csharp.Editor.App.Features.Debugging;

internal sealed record SavedBreakpoint(string File, int Line, string? Condition, bool Enabled);

/// <summary>Breakpoints de cada solução, pela chave da solução (o <c>.slnx</c>/<c>.sln</c> ou a pasta).</summary>
internal sealed record SavedBreakpoints(IReadOnlyDictionary<string, IReadOnlyList<SavedBreakpoint>> Solutions)
{
    public static readonly SavedBreakpoints Empty = new(new Dictionary<string, IReadOnlyList<SavedBreakpoint>>(StringComparer.Ordinal));

    public IReadOnlyList<SavedBreakpoint> Of(string solution) => Solutions.GetValueOrDefault(solution) ?? [];

    public SavedBreakpoints With(string solution, IReadOnlyList<SavedBreakpoint> breakpoints)
    {
        var solutions = new Dictionary<string, IReadOnlyList<SavedBreakpoint>>(Solutions, StringComparer.Ordinal);
        if (breakpoints.Count == 0)
            solutions.Remove(solution);
        else
            solutions[solution] = breakpoints;

        return new SavedBreakpoints(solutions);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SavedBreakpoints))]
internal sealed partial class SavedBreakpointsJsonContext : JsonSerializerContext;

internal interface IBreakpointStore
{
    Task<SavedBreakpoints> LoadAsync(CancellationToken cancellationToken);

    Task SaveAsync(SavedBreakpoints breakpoints, CancellationToken cancellationToken);
}

/// <summary>Breakpoints em <c>breakpoints.json</c> no diretório de dados do usuário, nunca no repositório da solução.</summary>
internal sealed class BreakpointStore(JsonFileStore files, AppPaths paths) : IBreakpointStore
{
    private string FilePath => Path.Combine(paths.UserDataDirectory, "breakpoints.json");

    public async Task<SavedBreakpoints> LoadAsync(CancellationToken cancellationToken) =>
        await files.ReadAsync(FilePath, SavedBreakpointsJsonContext.Default.SavedBreakpoints, cancellationToken) ?? SavedBreakpoints.Empty;

    public Task SaveAsync(SavedBreakpoints breakpoints, CancellationToken cancellationToken) =>
        files.WriteAsync(FilePath, breakpoints, SavedBreakpointsJsonContext.Default.SavedBreakpoints, cancellationToken);
}

/// <summary>Breakpoints só em memória (testes e uso sem diretório de dados).</summary>
internal sealed class InMemoryBreakpointStore : IBreakpointStore
{
    public SavedBreakpoints Saved { get; private set; } = SavedBreakpoints.Empty;

    public Task<SavedBreakpoints> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Saved);

    public Task SaveAsync(SavedBreakpoints breakpoints, CancellationToken cancellationToken)
    {
        Saved = breakpoints;
        return Task.CompletedTask;
    }
}