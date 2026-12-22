using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Persistence;

namespace Csharp.Editor.App.Features.Claude;

/// <summary>
/// O que a IDE guarda por solução: se a pasta é confiável e as últimas conversas, para reabrir de onde
/// parou. A conversa em si é do Claude Code; aqui fica só o que foi mostrado na tela.
/// </summary>
internal sealed record ClaudeSolutionState
{
    public const int MaxConversations = 10;
    public const int MaxEntries = 200;

    public static readonly ClaudeSolutionState Empty = new();

    public string? Root { get; init; }
    public bool IsTrusted { get; init; }

    /// <summary>Comando da conta escolhida por último nesta solução (ADR-0017).</summary>
    public string? Account { get; init; }

    /// <summary>Modelo e esforço escolhidos por último nesta solução; valem para as abas novas.</summary>
    public string? Model { get; init; }

    public string? Effort { get; init; }

    /// <summary>Conversas abertas em abas, na ordem. Nulo num estado gravado antes das abas.</summary>
    public IReadOnlyList<string>? OpenTabs { get; init; }

    /// <summary>Aba que estava à vista.</summary>
    public string? ActiveTab { get; init; }

    /// <summary>Da mais recente para a mais antiga.</summary>
    public IReadOnlyList<SavedConversation> Conversations { get; init; } = [];

    /// <summary>Grava a conversa no topo, no lugar da versão anterior dela.</summary>
    public ClaudeSolutionState With(SavedConversation conversation) => this with
    {
        Conversations =
        [
            conversation with { Entries = [.. conversation.Entries.TakeLast(MaxEntries)] },
            .. Conversations.Where(other => other.SessionId != conversation.SessionId).Take(MaxConversations - 1),
        ],
    };
}

/// <param name="Account">Comando da conta: a conversa só existe nela e é retomada com ela.</param>
internal sealed record SavedConversation(string SessionId, string Title, DateTimeOffset UpdatedAt, IReadOnlyList<SavedEntry> Entries, string? Account = null);

internal enum SavedEntryKind
{
    User,
    Assistant,
    Tool,
    Notice,
}

internal sealed record SavedEntry(SavedEntryKind Kind, string Text, string? Detail = null, bool IsError = false)
{
    public ToolState ToolState { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(ClaudeSolutionState))]
internal sealed partial class ClaudeStoreJsonContext : JsonSerializerContext;

internal interface IClaudeStore
{
    Task<ClaudeSolutionState> LoadAsync(string root, CancellationToken cancellationToken);
    Task SaveAsync(string root, ClaudeSolutionState state, CancellationToken cancellationToken);
}

internal sealed class ClaudeStore(JsonFileStore files, AppPaths paths) : IClaudeStore
{
    public async Task<ClaudeSolutionState> LoadAsync(string root, CancellationToken cancellationToken) =>
        await files.ReadAsync(PathFor(root), ClaudeStoreJsonContext.Default.ClaudeSolutionState, cancellationToken) ?? ClaudeSolutionState.Empty;

    public Task SaveAsync(string root, ClaudeSolutionState state, CancellationToken cancellationToken) =>
        files.WriteAsync(PathFor(root), state with { Root = root }, ClaudeStoreJsonContext.Default.ClaudeSolutionState, cancellationToken);

    private string PathFor(string root)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)))));
        return Path.Combine(paths.UserDataDirectory, "claude", $"{hash[..16]}.json");
    }
}