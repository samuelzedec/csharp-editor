using System.Text.Json;
using System.Threading.Channels;

using Csharp.Editor.Core.Agent;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Protocol.Agent;
using Csharp.Editor.Protocol.Tracing;
using Csharp.Editor.UnitTests.Protocol.Infrastructure;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.UnitTests.Protocol.Agent;

public sealed class ClaudeSessionTests : IAsyncDisposable
{
    private const string Init = """{"type":"system","subtype":"init","session_id":"s1","apiKeySource":"none"}""";
    private const string Completed = """{"type":"result","subtype":"success","is_error":false,"terminal_reason":"completed"}""";

    private readonly InMemoryLauncher _launcher = new();
    private readonly ClaudeSession _session;
    private readonly Channel<AgentEvent> _events = Channel.CreateUnbounded<AgentEvent>();

    public ClaudeSessionTests()
    {
        _session = new ClaudeSession(_launcher, NullLogger.Instance, NullProtocolTrace.Instance);
        _session.EventReceived += received => _events.Writer.TryWrite(received);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private Task<AgentEvent> NextAsync() => _events.Reader.ReadAsync(Token).AsTask().WaitAsync(TimeSpan.FromSeconds(5), Token);

    [Fact(DisplayName = "Deve enviar vários turnos ao mesmo processo")]
    [Trait("Category", "Success")]
    public async Task SendAsync_TwoTurns_ShouldReuseProcess()
    {
        // Arrange
        var text = new Faker("pt_BR").Lorem.Sentence() + "\n\"aspas\"";
        await _session.StartAsync("/repo", null, Token);
        var claude = _launcher.Started[0].Process;

        // Act
        await _session.SendAsync(text, Token);
        var first = await claude.ReceiveAsync(Token);
        await claude.EmitAsync(Init, Token);
        await claude.EmitAsync(Completed, Token);
        await NextAsync();
        await NextAsync();
        await _session.SendAsync("de novo", Token);
        await claude.ReceiveAsync(Token);

        // Assert
        using var message = JsonDocument.Parse(first);
        message.RootElement.GetProperty("message").GetProperty("content")[0].GetProperty("text").GetString().ShouldBe(text);
        _launcher.Started.Count.ShouldBe(1);
        _session.SessionId.ShouldBe("s1");
    }

    [Fact(DisplayName = "Deve retomar a mesma conversa depois de interromper")]
    [Trait("Category", "Success")]
    public async Task InterruptAsync_ActiveTurn_ShouldResumeSession()
    {
        // Arrange
        await _session.StartAsync("/repo", null, Token);
        await _session.SendAsync("conte", Token);
        await _launcher.Started[0].Process.EmitAsync(Init, Token);
        await NextAsync();

        // Act
        await _session.InterruptAsync(Token);
        var finished = await NextAsync();
        var sent = await _session.SendAsync("continue", Token);

        // Assert
        finished.ShouldBe(new AgentTurnFinished(AgentTurnOutcome.Interrupted, null));
        sent.IsSuccess.ShouldBeTrue();
        _launcher.Started[0].Process.WasInterrupted.ShouldBeTrue();
        _launcher.Started.Last().Resumed.ShouldBe("s1");
    }

    [Fact(DisplayName = "Deve avisar quando o processo cair e retomar no próximo envio")]
    [Trait("Category", "Failed")]
    public async Task ProcessExit_Unexpected_ShouldNotifyAndResumeOnSend()
    {
        // Arrange
        await _session.StartAsync("/repo", null, Token);
        await _launcher.Started[0].Process.EmitAsync(Init, Token);
        await NextAsync();

        // Act
        _launcher.Started[0].Process.Exit();
        var exited = await NextAsync();
        await _session.SendAsync("oi", Token);

        // Assert
        exited.ShouldBe(new AgentProcessExited(1, "falhou"));
        _launcher.Started.Select(run => run.Resumed).ShouldBe([null, "s1"]);
    }

    [Fact(DisplayName = "Deve descartar linhas inválidas sem derrubar a conversa")]
    [Trait("Category", "Failed")]
    public async Task ReadLoop_InvalidLine_ShouldContinue()
    {
        // Arrange
        await _session.StartAsync("/repo", null, Token);

        // Act
        await _launcher.Started[0].Process.EmitAsync("isto não é json", Token);
        await _launcher.Started[0].Process.EmitAsync(Init, Token);

        // Assert
        (await NextAsync()).ShouldBeOfType<AgentSessionStarted>();
    }

    [Fact(DisplayName = "Não deve iniciar o processo sem conta conectada")]
    [Trait("Category", "Failed")]
    public async Task StartAsync_LoggedOut_ShouldFail()
    {
        // Arrange
        _launcher.Account = Error.Unavailable("desconectado", ClaudeCodes.NotLoggedIn);

        // Act
        var started = await _session.StartAsync("/repo", null, Token);

        // Assert
        started.IsFailure.ShouldBeTrue();
        started.Error.Code.ShouldBe(ClaudeCodes.NotLoggedIn);
        _launcher.Started.ShouldBeEmpty();
    }

    [Theory(DisplayName = "Só a resposta clara de desconectado deve bloquear")]
    [Trait("Category", "Success")]
    [InlineData("""{"loggedIn":false}""", true)]
    [InlineData("""{"loggedIn":true}""", false)]
    [InlineData("texto", false)]
    [InlineData("{}", false)]
    public void IsLoggedOut_ShouldBeTolerant(string status, bool expected) => ClaudeLauncher.IsLoggedOut(status).ShouldBe(expected);

    private const string Models = """{"models":[{"value":"default","displayName":"Default (recommended)","supportsEffort":true,"supportedEffortLevels":["low","high"]},{"value":"haiku","displayName":"Haiku 5.5","supportsEffort":false}],"account":{}}""";

    /// <summary>
    /// Responde ao <c>initialize</c>, ao <c>get_settings</c> e, se pedido, ao <c>get_context_usage</c> que a sessão
    /// manda ao abrir o processo, para o próximo pedido lido pelo teste ser o dele.
    /// </summary>
    private static async Task AnswerStartupAsync(InMemoryClaude claude, bool answerContext = true)
    {
        var (initialize, request) = await claude.ReceiveControlAsync(Token);
        request.GetProperty("subtype").GetString().ShouldBe("initialize");
        await claude.RespondAsync(initialize, Models, Token);
        var (settings, _) = await claude.ReceiveControlAsync(Token);
        await claude.RespondAsync(settings, """{"applied":{"model":"claude-opus-5-6","effort":"low"}}""", Token);
        if (!answerContext)
            return;

        var (context, _) = await claude.ReceiveControlAsync(Token);
        await claude.RespondAsync(context, """{"totalTokens":10,"maxTokens":100}""", Token);
    }

    [Fact(DisplayName = "Deve anunciar os modelos da conta e o esforço em uso assim que o processo abre")]
    [Trait("Category", "Success")]
    public async Task StartAsync_Initialize_ShouldRaiseCapabilities()
    {
        // Arrange
        await _session.StartAsync("/repo", null, Token);
        var claude = _launcher.Started[0].Process;

        // Act
        await AnswerStartupAsync(claude);
        var received = await NextAsync();

        // Assert
        var capabilities = received.ShouldBeOfType<AgentCapabilities>();
        capabilities.Models.Select(model => (model.Value, model.DisplayName, model.EffortLevels.Count)).ShouldBe([("default", "Default (recommended)", 2), ("haiku", "Haiku 5.5", 0)]);
        (capabilities.Model, capabilities.Effort).ShouldBe(("claude-opus-5-6", "low"));
    }

    [Fact(DisplayName = "Deve trocar o modelo no processo aberto, sem reiniciar")]
    [Trait("Category", "Success")]
    public async Task SetModelAsync_OpenProcess_ShouldSendControlRequest()
    {
        // Arrange
        await _session.StartAsync("/repo", null, Token);
        var claude = _launcher.Started[0].Process;
        await AnswerStartupAsync(claude);

        // Act
        var changing = _session.SetModelAsync("sonnet", Token);
        var (id, request) = await claude.ReceiveControlAsync(Token);
        await claude.RespondAsync(id, """{"model":"claude-sonnet-5-6"}""", Token);
        var changed = await changing;

        // Assert
        changed.IsSuccess.ShouldBeTrue();
        request.GetProperty("subtype").GetString().ShouldBe("set_model");
        request.GetProperty("model").GetString().ShouldBe("sonnet");
        _launcher.Started.Count.ShouldBe(1);
    }

    [Fact(DisplayName = "Deve trocar o esforço pela configuração aplicada à sessão")]
    [Trait("Category", "Success")]
    public async Task SetEffortAsync_OpenProcess_ShouldApplyFlagSettings()
    {
        // Arrange
        await _session.StartAsync("/repo", null, Token);
        var claude = _launcher.Started[0].Process;
        await AnswerStartupAsync(claude);

        // Act
        var changing = _session.SetEffortAsync("high", Token);
        var (id, request) = await claude.ReceiveControlAsync(Token);
        await claude.RespondAsync(id, "{}", Token);
        var changed = await changing;

        // Assert
        changed.IsSuccess.ShouldBeTrue();
        request.GetProperty("subtype").GetString().ShouldBe("apply_flag_settings");
        request.GetProperty("settings").GetProperty("effortLevel").GetString().ShouldBe("high");
    }

    [Fact(DisplayName = "Deve devolver o motivo quando o Claude Code recusa a troca")]
    [Trait("Category", "Failed")]
    public async Task SetModelAsync_Refused_ShouldFail()
    {
        // Arrange
        await _session.StartAsync("/repo", null, Token);
        var claude = _launcher.Started[0].Process;
        await AnswerStartupAsync(claude);

        // Act
        var changing = _session.SetModelAsync("inexistente", Token);
        var (id, _) = await claude.ReceiveControlAsync(Token);
        await claude.RespondAsync(id, null, Token);
        var changed = await changing;

        // Assert
        changed.IsFailure.ShouldBeTrue();
        changed.Error.Code.ShouldBe(ClaudeCodes.Refused);
        changed.Error.Message.ShouldContain("Unsupported control request subtype");
    }

    [Fact(DisplayName = "Deve abrir os próximos processos com o modelo e o esforço escolhidos antes")]
    [Trait("Category", "Success")]
    public async Task SetModelAsync_BeforeStart_ShouldPassToNextProcesses()
    {
        // Arrange
        await _session.SetModelAsync("haiku", Token);
        await _session.SetEffortAsync("max", Token);

        // Act
        await _session.StartAsync("/repo", null, Token);
        var claude = _launcher.Started[0].Process;
        await _session.SendAsync("oi", Token);
        await claude.ReceiveAsync(Token);
        await _session.InterruptAsync(Token);
        await UntilAsync(() => _launcher.Started.Count == 2);

        // Assert
        _launcher.Choices.ShouldBe([("haiku", "max"), ("haiku", "max")]);
    }

    [Fact(DisplayName = "Deve informar a ocupação do contexto ao abrir o processo e depois de cada resposta")]
    [Trait("Category", "Success")]
    public async Task ContextUsage_StartAndTurn_ShouldRaiseContext()
    {
        // Arrange
        static string Usage(int tokens) => $$$"""{"totalTokens":{{{tokens}}},"maxTokens":400000,"categories":[{"id":"messages","name":"Messages","tokens":{{{tokens}}},"kind":"used"}]}""";
        await _session.StartAsync("/repo", null, Token);
        var claude = _launcher.Started[0].Process;
        await AnswerStartupAsync(claude, answerContext: false);

        // Act
        var (opening, request) = await claude.ReceiveControlAsync(Token);
        await claude.RespondAsync(opening, Usage(28_869), Token);
        await _session.SendAsync("oi", Token);
        await claude.ReceiveAsync(Token);
        await claude.EmitAsync(Completed, Token);
        var (afterTurn, _) = await claude.ReceiveControlAsync(Token);
        await claude.RespondAsync(afterTurn, Usage(31_000), Token);
        List<AgentEvent> received = [];
        while (received.OfType<AgentContextChanged>().Count() < 2)
            received.Add(await NextAsync());

        // Assert
        request.GetProperty("subtype").GetString().ShouldBe("get_context_usage");
        received.OfType<AgentContextChanged>().Select(changed => changed.Context.UsedTokens).ShouldBe([28_869L, 31_000L]);
        received.Select(item => item.GetType()).ShouldBe([typeof(AgentCapabilities), typeof(AgentContextChanged), typeof(AgentTurnFinished), typeof(AgentContextChanged)]);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Token);
        limit.CancelAfter(TimeSpan.FromSeconds(5));
        while (!condition())
            await Task.Delay(5, limit.Token);
    }

    public ValueTask DisposeAsync() => _session.DisposeAsync();
}