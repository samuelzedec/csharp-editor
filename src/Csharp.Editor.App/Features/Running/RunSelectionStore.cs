using System.Text.Json.Serialization;

using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Persistence;
using Csharp.Editor.Core.Running;

namespace Csharp.Editor.App.Features.Running;

/// <summary>A última configuração escolhida na barra de execução, por solução.</summary>
internal sealed record RunSelections(IReadOnlyDictionary<string, RunSelection> Solutions)
{
    public static readonly RunSelections Empty = new(new Dictionary<string, RunSelection>(StringComparer.Ordinal));

    public RunSelection? Of(string solution) => Solutions.GetValueOrDefault(solution);

    public RunSelections With(string solution, RunSelection selection) =>
        new(new Dictionary<string, RunSelection>(Solutions, StringComparer.Ordinal) { [solution] = selection });
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RunSelections))]
internal sealed partial class RunSelectionsJsonContext : JsonSerializerContext;

internal interface IRunSelectionStore
{
    Task<RunSelections> LoadAsync(CancellationToken cancellationToken);

    Task SaveAsync(RunSelections selections, CancellationToken cancellationToken);
}

/// <summary>Escolhas em <c>run-selection.json</c> no diretório de dados do usuário, nunca na solução.</summary>
internal sealed class RunSelectionStore(JsonFileStore files, AppPaths paths) : IRunSelectionStore
{
    private string FilePath => Path.Combine(paths.UserDataDirectory, "run-selection.json");

    public async Task<RunSelections> LoadAsync(CancellationToken cancellationToken) =>
        await files.ReadAsync(FilePath, RunSelectionsJsonContext.Default.RunSelections, cancellationToken) ?? RunSelections.Empty;

    public Task SaveAsync(RunSelections selections, CancellationToken cancellationToken) =>
        files.WriteAsync(FilePath, selections, RunSelectionsJsonContext.Default.RunSelections, cancellationToken);
}

/// <summary>Escolhas só em memória (testes e uso sem diretório de dados).</summary>
internal sealed class InMemoryRunSelectionStore : IRunSelectionStore
{
    public RunSelections Saved { get; private set; } = RunSelections.Empty;

    public Task<RunSelections> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Saved);

    public Task SaveAsync(RunSelections selections, CancellationToken cancellationToken)
    {
        Saved = selections;
        return Task.CompletedTask;
    }
}