using System.Threading.Channels;

using Csharp.Editor.Core.Agent;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Protocol.Agent;
using Csharp.Editor.Protocol.Agent.Mcp;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.IntegrationTests.Agent;

/// <summary>
/// Contra o Claude Code instalado e a conta de quem roda. Consome o plano, então só executa com
/// <c>CSHARP_EDITOR_CLAUDE_TESTS=1</c>.
/// </summary>
public sealed class ClaudeConversationTests
{
    private const string Variable = "CSHARP_EDITOR_CLAUDE_TESTS";
    private const string Reason = $"Consome a assinatura do Claude; ligue com {Variable}=1.";
    private static readonly TimeSpan TurnTimeout = TimeSpan.FromSeconds(90);

    public static bool IsEnabled => Environment.GetEnvironmentVariable(Variable) == "1";

    [Fact(DisplayName = "Deve gravar a edição aceita e respeitar a recusada", Skip = Reason, SkipUnless = nameof(IsEnabled))]
    [Trait("Category", "Success")]
    public async Task Edit_AllowedThenDenied_ShouldFollowDecision()
    {
        // Arrange
        await using var conversation = await Conversation.StartAsync();
        var file = conversation.Workspace.PathOf("src", "Sample.Domain", "Orders", "OrderStatus.cs");

        // Act
        await conversation.AskAsync("Com a ferramenta Edit, acrescente a linha \"// aceito\" no topo de src/Sample.Domain/Orders/OrderStatus.cs. Nada mais.");
        var accepted = await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken);
        var context = await conversation.WaitForAsync(received => received is AgentContextChanged);
        conversation.Decision = new AgentPermissionDecision.Deny("Não quero essa mudança. Não tente de novo.");
        await conversation.AskAsync("Agora troque \"// aceito\" por \"// recusado\" no mesmo arquivo.");
        var denied = await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken);

        // Assert
        accepted.ShouldStartWith("// aceito");
        denied.ShouldBe(accepted);
        conversation.Requests.OfType<AgentEditRequest>().Count().ShouldBe(2);
        var window = context.ShouldBeOfType<AgentContextChanged>().Context;
        window.UsedTokens.ShouldBePositive();
        window.MaxTokens.ShouldBeGreaterThan(window.UsedTokens);
        window.Parts.ShouldContain(part => part.Id == "messages");
    }

    [Fact(DisplayName = "Deve lembrar da conversa depois de interromper", Skip = Reason, SkipUnless = nameof(IsEnabled))]
    [Trait("Category", "Success")]
    public async Task Interrupt_ThenSend_ShouldKeepContext()
    {
        // Arrange
        await using var conversation = await Conversation.StartAsync();

        // Act
        await conversation.Session.SendAsync("Guarde a palavra ABACAXI. Depois conte de 1 a 400 por extenso, um por linha.", TestContext.Current.CancellationToken);
        await conversation.WaitForAsync(received => received is AgentTextDelta);
        await conversation.Session.InterruptAsync(TestContext.Current.CancellationToken);
        var interrupted = await conversation.WaitForAsync(received => received is AgentTurnFinished);
        var answer = await conversation.AskAsync("Qual palavra pedi para guardar? Responda só ela.");

        // Assert
        interrupted.ShouldBeOfType<AgentTurnFinished>().Outcome.ShouldBe(AgentTurnOutcome.Interrupted);
        answer.ShouldContain("ABACAXI");
    }

    private sealed class Conversation : IAsyncDisposable
    {
        private readonly Channel<AgentEvent> _events = Channel.CreateUnbounded<AgentEvent>();
        private readonly McpServer _server;

        private Conversation()
        {
            var approval = new ApprovalTool { Handler = Decide };
            _server = new McpServer([approval], NullLoggerFactory.Instance);
            var options = new ClaudeOptions { LogsDirectory = Workspace.Root, BridgeCommand = [BridgeExecutable(), AgentBridge.Argument] };
            Session = new ClaudeSession(options, new AgentSessionOptions(Command: null, Model: "haiku"), _server, NullLoggerFactory.Instance);
            Session.EventReceived += received => _events.Writer.TryWrite(received);
        }

        public SampleWorkspace Workspace { get; } = SampleWorkspace.Copy("SampleSolution");
        public ClaudeSession Session { get; }
        public List<AgentPermissionRequest> Requests { get; } = [];
        public AgentPermissionDecision Decision { get; set; } = AgentPermissionDecision.Allowed;

        public static async Task<Conversation> StartAsync()
        {
            var conversation = new Conversation();
            conversation._server.Start();
            var started = await conversation.Session.StartAsync(conversation.Workspace.Root, null, TestContext.Current.CancellationToken);
            started.IsSuccess.ShouldBeTrue(started.Error?.Message);
            return conversation;
        }

        private Task<AgentPermissionDecision> Decide(AgentPermissionRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(Decision);
        }

        public async Task<string> AskAsync(string message)
        {
            var sent = await Session.SendAsync(message, TestContext.Current.CancellationToken);
            sent.IsSuccess.ShouldBeTrue(sent.Error?.Message);
            var text = string.Empty;
            var finished = await WaitForAsync(received =>
            {
                if (received is AgentTextCompleted completed)
                    text = completed.Text;

                return received is AgentTurnFinished or AgentProcessExited;
            });
            var turn = finished.ShouldBeOfType<AgentTurnFinished>();
            (turn.Outcome, turn.Message).ShouldBe((AgentTurnOutcome.Completed, null));
            turn.Tokens.ShouldNotBeNull().Read.ShouldBePositive();
            return text;
        }

        public async Task<AgentEvent> WaitForAsync(Func<AgentEvent, bool> predicate)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TurnTimeout);
            await foreach (var received in _events.Reader.ReadAllAsync(timeout.Token))
            {
                if (predicate(received))
                    return received;
            }

            throw new InvalidOperationException("A conversa terminou sem o evento esperado.");
        }

        private static string BridgeExecutable()
        {
            var output = new DirectoryInfo(AppContext.BaseDirectory);
            var name = OperatingSystem.IsWindows() ? "Csharp.Editor.App.exe" : "Csharp.Editor.App";
            var path = Path.Combine(RepositoryPaths.Root, "src", "Csharp.Editor.App", "bin", output.Parent!.Name, output.Name, name);
            File.Exists(path).ShouldBeTrue($"Compile a solução antes: {path}");
            return path;
        }

        public async ValueTask DisposeAsync()
        {
            await Session.DisposeAsync();
            await _server.DisposeAsync();
            Workspace.Dispose();
        }
    }
}