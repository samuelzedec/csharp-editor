using System.IO.Pipelines;
using System.Text;
using System.Text.Json;

using Csharp.Editor.Core.Agent;
using Csharp.Editor.Protocol.Agent;
using Csharp.Editor.Protocol.Agent.Mcp;
using Csharp.Editor.Protocol.JsonRpc;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.UnitTests.Protocol.Agent;

/// <summary>Conversa com o servidor MCP pela ponte e pelo pipe reais, como o Claude Code faz.</summary>
public sealed class McpServerTests : IAsyncDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly ApprovalTool _approval = new();
    private readonly McpServer _server;
    private readonly Pipe _toBridge = new();
    private readonly Pipe _fromBridge = new();
    private readonly LineMessageReader _reader;
    private readonly Task<int> _bridge;

    public McpServerTests()
    {
        _server = new McpServer([_approval], NullLoggerFactory.Instance);
        _server.Start();
        _reader = new LineMessageReader(_fromBridge.Reader);
        _bridge = AgentBridge.RunAsync(_server.PipeName, _toBridge.Reader.AsStream(), _fromBridge.Writer.AsStream(), TestContext.Current.CancellationToken);
    }

    private Task SendAsync(string json) => _toBridge.Writer.WriteAsync(Encoding.UTF8.GetBytes(json + "\n"), TestContext.Current.CancellationToken).AsTask();

    private async Task<JsonElement> ReceiveAsync()
    {
        var line = await _reader.ReadAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(Timeout, TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(line!);
        return document.RootElement.Clone();
    }

    private async Task<JsonElement> ApproveAsync(string toolName, string input)
    {
        await SendAsync($$$"""{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"approve","arguments":{"tool_name":"{{{toolName}}}","input":{{{input}}},"tool_use_id":"t1"} } }""");
        var response = await ReceiveAsync();
        using var answer = JsonDocument.Parse(response.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!);
        return answer.RootElement.Clone();
    }

    [Fact(DisplayName = "Deve responder ao initialize com a versão pedida e listar as ferramentas")]
    [Trait("Category", "Success")]
    public async Task Handshake_ShouldExposeTools()
    {
        // Act
        await SendAsync("""{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"2025-11-25"}}""");
        var initialize = await ReceiveAsync();
        await SendAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        await SendAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        var list = await ReceiveAsync();

        // Assert
        initialize.GetProperty("result").GetProperty("protocolVersion").GetString().ShouldBe("2025-11-25");
        list.GetProperty("result").GetProperty("tools").EnumerateArray().Select(tool => tool.GetProperty("name").GetString()).ShouldBe(["approve"]);
    }

    [Fact(DisplayName = "Deve entregar a edição para revisão e devolver a entrada original quando aceita")]
    [Trait("Category", "Success")]
    public async Task Approve_AllowedEdit_ShouldReturnInput()
    {
        // Arrange
        AgentPermissionRequest? received = null;
        _approval.Handler = (request, _) =>
        {
            received = request;
            return Task.FromResult(AgentPermissionDecision.Allowed);
        };

        // Act
        var answer = await ApproveAsync("Edit", """{"file_path":"/a.cs","old_string":"x","new_string":"y","replace_all":true}""");

        // Assert
        received.ShouldBe(new AgentEditRequest("t1", "Edit", "/a.cs", "x", "y", ReplaceAll: true));
        answer.GetProperty("behavior").GetString().ShouldBe("allow");
        answer.GetProperty("updatedInput").GetProperty("new_string").GetString().ShouldBe("y");
    }

    [Fact(DisplayName = "Deve levar o motivo da recusa até o agente")]
    [Trait("Category", "Success")]
    public async Task Approve_Denied_ShouldReturnReason()
    {
        // Arrange
        var reason = new Faker("pt_BR").Lorem.Sentence();
        _approval.Handler = (_, _) => Task.FromResult<AgentPermissionDecision>(new AgentPermissionDecision.Deny(reason));

        // Act
        var answer = await ApproveAsync("Bash", """{"command":"rm x"}""");

        // Assert
        answer.GetProperty("behavior").GetString().ShouldBe("deny");
        answer.GetProperty("message").GetString().ShouldBe(reason);
    }

    [Fact(DisplayName = "Deve somar as respostas às perguntas do agente")]
    [Trait("Category", "Success")]
    public async Task Approve_AnsweredQuestion_ShouldReturnAnswers()
    {
        // Arrange
        _approval.Handler = (request, _) => Task.FromResult<AgentPermissionDecision>(
            new AgentPermissionDecision.Answer(new Dictionary<string, string> { [((AgentQuestionRequest)request).Questions[0].Text] = "Verde" }));

        // Act
        var answer = await ApproveAsync("AskUserQuestion", """{"questions":[{"question":"Cor?","header":"Cor","options":[{"label":"Azul"},{"label":"Verde"}],"multiSelect":false}]}""");

        // Assert
        answer.GetProperty("updatedInput").GetProperty("answers").GetProperty("Cor?").GetString().ShouldBe("Verde");
        answer.GetProperty("updatedInput").GetProperty("questions").GetArrayLength().ShouldBe(1);
    }

    [Fact(DisplayName = "Deve recusar quando ninguém puder aprovar")]
    [Trait("Category", "Failed")]
    public async Task Approve_WithoutHandler_ShouldDeny() =>
        (await ApproveAsync("Bash", """{"command":"ls"}""")).GetProperty("behavior").GetString().ShouldBe("deny");

    [Fact(DisplayName = "Deve cancelar o pedido pendente quando o Claude Code encerrar")]
    [Trait("Category", "Failed")]
    public async Task Approve_ClientDisconnected_ShouldCancelHandler()
    {
        // Arrange
        var waiting = new TaskCompletionSource();
        var cancelled = new TaskCompletionSource();
        _approval.Handler = async (_, cancellationToken) =>
        {
            cancellationToken.Register(() => cancelled.TrySetResult());
            waiting.SetResult();
            await Task.Delay(System.Threading.Timeout.Infinite, cancellationToken);
            return AgentPermissionDecision.Allowed;
        };
        await SendAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"approve","arguments":{"tool_name":"Bash","input":{"command":"ls"}}}}""");
        await waiting.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);

        // Act
        await _toBridge.Writer.CompleteAsync();

        // Assert
        await cancelled.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);
        (await _bridge).ShouldBe(0);
    }

    public async ValueTask DisposeAsync()
    {
        await _toBridge.Writer.CompleteAsync();
        await _bridge;
        await _server.DisposeAsync();
    }
}