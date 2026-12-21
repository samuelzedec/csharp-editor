using System.Text;

using Csharp.Editor.Protocol.Tracing;

namespace Csharp.Editor.UnitTests.Protocol.Tracing;

public sealed class FileProtocolTraceTests
{
    [Fact(DisplayName = "BugFix: deve gravar todas as mensagens enviadas e recebidas ao descartar o trace")]
    [Trait("Category", "Success")]
    public async Task BugFix_DisposeAsync_ShouldFlushSentAndReceivedMessages()
    {
        // Arrange
        var faker = new Faker();
        var path = Path.Combine(Path.GetTempPath(), $"trace-{faker.Random.Guid():N}.log");
        var (sent, received) = (faker.Lorem.Sentence(), faker.Lorem.Sentence());
        var trace = new FileProtocolTrace(path);

        // Act
        trace.Sent(Encoding.UTF8.GetBytes(sent));
        trace.Received(Encoding.UTF8.GetBytes(received));
        await trace.DisposeAsync();
        var lines = await File.ReadAllLinesAsync(path, TestContext.Current.CancellationToken);
        File.Delete(path);

        // Assert
        lines.Length.ShouldBe(2);
        lines[0].ShouldEndWith($"--> {sent}");
        lines[1].ShouldEndWith($"<-- {received}");
    }
}