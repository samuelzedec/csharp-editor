using System.IO.Pipelines;
using System.Text;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Protocol.Agent;
using Csharp.Editor.Protocol.JsonRpc;

namespace Csharp.Editor.UnitTests.Protocol.Infrastructure;

/// <summary>Processo do Claude Code em memória: o teste escreve o stdout e lê o stdin.</summary>
internal sealed class InMemoryClaude : IClaudeProcess
{
    private readonly Pipe _input = new();
    private readonly Pipe _output = new();
    private readonly LineMessageReader _received;

    public InMemoryClaude()
    {
        _received = new LineMessageReader(_input.Reader);
        Input = _input.Writer.AsStream();
        Output = _output.Reader.AsStream();
    }

    public Stream Input { get; }
    public Stream Output { get; }
    public bool WasInterrupted { get; private set; }

    public async Task<string> ReceiveAsync(CancellationToken cancellationToken) =>
        Encoding.UTF8.GetString((await _received.ReadAsync(cancellationToken))!);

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

    public Result<IClaudeProcess> Start(string workingDirectory, string? resumeSessionId)
    {
        var process = new InMemoryClaude();
        Started.Add((process, resumeSessionId));
        return process;
    }
}