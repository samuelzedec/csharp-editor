using Csharp.Editor.App.Features.Claude;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Persistence;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.UnitTests.App.Features.Claude;

public sealed class ClaudeStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"claude-store-{Guid.NewGuid():N}");
    private readonly ClaudeStore _store;

    public ClaudeStoreTests() =>
        _store = new ClaudeStore(new JsonFileStore(NullLogger<JsonFileStore>.Instance), new AppPaths { UserDataDirectory = _directory, LogsDirectory = _directory });

    private CancellationToken Token => TestContext.Current.CancellationToken;

    private static SavedConversation Conversation(string id, int entries = 1) =>
        new(id, $"título {id}", new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero), [.. Enumerable.Range(0, entries).Select(i => new SavedEntry(SavedEntryKind.User, $"{i}"))]);

    [Fact(DisplayName = "Deve recuperar a confiança e a conversa só da solução em que foram guardadas")]
    [Trait("Category", "Success")]
    public async Task SaveAsync_OneSolution_ShouldNotLeakToAnother()
    {
        // Arrange
        var entry = new SavedEntry(SavedEntryKind.Tool, "Editar", "A.cs") { ToolState = ToolState.Refused };
        var state = new ClaudeSolutionState { IsTrusted = true }.With(Conversation("s1") with { Entries = [entry] });

        // Act
        await _store.SaveAsync(Path.Combine(_directory, "um"), state, Token);
        var same = await _store.LoadAsync(Path.Combine(_directory, "um") + Path.DirectorySeparatorChar, Token);
        var other = await _store.LoadAsync(Path.Combine(_directory, "dois"), Token);

        // Assert
        same.IsTrusted.ShouldBeTrue();
        same.Conversations.ShouldHaveSingleItem().Entries.ShouldBe([entry]);
        other.IsTrusted.ShouldBeFalse();
        other.Conversations.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve manter as últimas conversas, sem repetir a mesma e com o fim de cada uma")]
    [Trait("Category", "Success")]
    public void With_ManyConversations_ShouldKeepMostRecent()
    {
        // Arrange
        var state = Enumerable.Range(0, 12).Aggregate(ClaudeSolutionState.Empty, (current, i) => current.With(Conversation($"s{i}")));

        // Act
        var updated = state.With(Conversation("s5", entries: 250));

        // Assert
        updated.Conversations.Count.ShouldBe(ClaudeSolutionState.MaxConversations);
        updated.Conversations.Count(conversation => conversation.SessionId == "s5").ShouldBe(1);
        updated.Conversations[0].Entries.Count.ShouldBe(ClaudeSolutionState.MaxEntries);
        updated.Conversations[0].Entries[^1].Text.ShouldBe("249");
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }
}