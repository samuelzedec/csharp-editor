using Csharp.Editor.Testing;
using Csharp.Editor.Testing.VSTest;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.UnitTests.Testing;

public sealed class VSTestSessionTests
{
    [Fact(DisplayName = "Deve usar a versão menor quando o vstest.console responde uma versão mais antiga")]
    [Trait("Category", "Success")]
    public async Task HandshakeAsync_OlderConsole_ShouldUseItsVersion()
    {
        // Arrange
        var (client, server) = DuplexStream.CreatePair();
        var console = new FakeVSTestConsole(server);
        await using var session = new VSTestSession(client, NullLogger.Instance);

        // Act
        var serverSide = console.HandshakeAsync(version: 6);
        var handshake = await session.HandshakeAsync(TestContext.Current.CancellationToken);
        await serverSide;
        await session.SendAsync(VSTestMessageTypes.Abort, TestContext.Current.CancellationToken);

        // Assert
        handshake.IsSuccess.ShouldBeTrue();
        session.ProtocolVersion.ShouldBe(6);
        (await console.ReceiveAsync())["Version"]!.GetValue<int>().ShouldBe(6);
    }

    [Fact(DisplayName = "Deve falhar a negociação quando a primeira mensagem não confirma a conexão")]
    [Trait("Category", "Failed")]
    public async Task HandshakeAsync_UnexpectedFirstMessage_ShouldFail()
    {
        // Arrange
        var (client, server) = DuplexStream.CreatePair();
        await using var session = new VSTestSession(client, NullLogger.Instance);
        await new FakeVSTestConsole(server).SendAsync("""{"MessageType":"TestExecution.Completed"}""");

        // Act
        var handshake = await session.HandshakeAsync(TestContext.Current.CancellationToken);

        // Assert
        handshake.IsFailure.ShouldBeTrue();
        handshake.Error.Code.ShouldBe(TestingCodes.ProtocolFailed);
    }

    [Fact(DisplayName = "Deve mandar as mensagens de log do console para o log, sem entregá-las")]
    [Trait("Category", "Success")]
    public async Task ReceiveAsync_SessionMessage_ShouldBeSkipped()
    {
        // Arrange
        var (client, server) = DuplexStream.CreatePair();
        var console = new FakeVSTestConsole(server);
        await using var session = new VSTestSession(client, NullLogger.Instance);
        await console.SendAsync(FakeVSTestConsole.Message("TestSession.Message", """{"MessageLevel":2,"Message":"aviso"}"""));
        await console.SendAsync(FakeVSTestConsole.Message("TestExecution.StatsChange", "{}"));

        // Act
        var message = await session.ReceiveAsync(TestContext.Current.CancellationToken);

        // Assert
        message.ShouldNotBeNull().MessageType.ShouldBe("TestExecution.StatsChange");
    }
}