using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Protocol.Agent;
using Csharp.Editor.Protocol.JsonRpc;

namespace Csharp.Editor.UnitTests.Protocol.Infrastructure;

/// <summary>
/// Processo do Claude Code em memória: o teste escreve o stdout e lê o stdin. Os pedidos de controle da IDE
/// ficam numa fila à parte, para os testes de conversa verem só as mensagens do usuário.
/// </summary>
internal sealed class InMemoryClaude : IClaudeProcess
{
    private readonly Pipe _input = new();
    private readonly Pipe _output = new();
    private readonly Channel<string> _messages = Channel.CreateUnbounded<string>();
    private readonly Channel<JsonElement> _controls = Channel.CreateUnbounded<JsonElement>();

    public InMemoryClaude()
    {
        Input = _input.Writer.AsStream();
        Output = _output.Reader.AsStream();
        _ = PumpAsync(new LineMessageReader(_input.Reader));
    }

    public Stream Input { get; }
    public Stream Output { get; }
    public bool WasInterrupted { get; private set; }

    public async Task<string> ReceiveAsync(CancellationToken cancellationToken) =>
        await _messages.Reader.ReadAsync(cancellationToken);

    /// <summary>Próximo pedido de controle (o objeto <c>request</c>, com o <c>request_id</c> ao lado).</summary>
    public async Task<(string Id, JsonElement Request)> ReceiveControlAsync(CancellationToken cancellationToken)
    {
        var control = await _controls.Reader.ReadAsync(cancellationToken);
        return (control.GetProperty("request_id").GetString()!, control.GetProperty("request"));
    }

    /// <summary>Responde a um pedido de controle; sem <paramref name="body"/>, responde com erro.</summary>
    public Task RespondAsync(string requestId, string? body, CancellationToken cancellationToken) =>
        EmitAsync(body is null
            ? $$$"""{"type":"control_response","response":{"subtype":"error","request_id":"{{{requestId}}}","error":"Unsupported control request subtype"}}"""
            : $$$"""{"type":"control_response","response":{"subtype":"success","request_id":"{{{requestId}}}","response":{{{body}}}}}""", cancellationToken);

    private async Task PumpAsync(LineMessageReader reader)
    {
        try
        {
            while (await reader.ReadAsync(CancellationToken.None) is { } line)
            {
                var text = Encoding.UTF8.GetString(line);
                using var document = JsonDocument.Parse(text);
                if (document.RootElement.TryGetProperty("type", out var type) && type.GetString() == "control_request")
                    _controls.Writer.TryWrite(document.RootElement.Clone());
                else
                    _messages.Writer.TryWrite(text);
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
        }
    }

    public Task EmitAsync(string json, CancellationToken cancellationToken) =>
        _output.Writer.WriteAsync(Encoding.UTF8.GetBytes(json + "\n"), cancellationToken).AsTask();

    public void Exit() => _output.Writer.Complete();

    public void Interrupt()
    {
        WasInterrupted = true;
        Exit();
    }

    public Task<(int? ExitCode, string? Detail)> WaitForExitAsync() => Task.FromResult<(int?, string?)>((1, "falhou"));

    public ValueTask DisposeAsync()
    {
        Exit();
        return ValueTask.CompletedTask;
    }
}

internal sealed class InMemoryLauncher : IClaudeLauncher
{
    public List<(InMemoryClaude Process, string? Resumed)> Started { get; } = [];

    public Result Account { get; set; } = Result.Success();

    public Task<Result> CheckAccountAsync(CancellationToken cancellationToken) => Task.FromResult(Account);

    public List<(string? Model, string? Effort)> Choices { get; } = [];

    public Result<IClaudeProcess> Start(string workingDirectory, string? resumeSessionId, string? model, string? effort)
    {
        Choices.Add((model, effort));
        var process = new InMemoryClaude();
        Started.Add((process, resumeSessionId));
        return process;
    }
}