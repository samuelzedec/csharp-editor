using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Terminal.Emulation;
using Csharp.Editor.Terminal.Sessions;

namespace Csharp.Editor.UnitTests.App.Features.Terminal;

/// <summary>Sessão sem PTY: emulador real, guarda o que foi escrito e deixa o teste encerrar o shell.</summary>
internal sealed class FakeTerminalSession(TerminalStartOptions options) : ITerminalSession
{
    private readonly List<byte> _written = [];

    public TerminalStartOptions Options { get; } = options;

    public TerminalEmulator Emulator { get; } = new(options.Columns, options.Rows);

    public Lock SyncRoot { get; } = new();

    public string ShellName => "zsh";

    public bool HasExited { get; private set; }

    public int ProcessId { get; init; } = 4321;

    public bool IsDisposed { get; private set; }

    public List<(int Columns, int Rows)> Resizes { get; } = [];

    public string Written => System.Text.Encoding.UTF8.GetString([.. _written]);

    public event Action? OutputReceived;

    public event Action<int?>? Exited;

    public void Write(ReadOnlySpan<byte> data) => _written.AddRange(data.ToArray());

    public void Resize(int columns, int rows)
    {
        Resizes.Add((columns, rows));
        Emulator.Resize(columns, rows);
    }

    public void Output(string text)
    {
        Emulator.Feed(text);
        OutputReceived?.Invoke();
    }

    public void Exit(int code)
    {
        HasExited = true;
        Exited?.Invoke(code);
    }

    public int Terminations { get; private set; }

    public Task TerminateAsync()
    {
        Terminations++;
        if (!HasExited)
            Exit(143);

        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        IsDisposed = true;
        return ValueTask.CompletedTask;
    }
}

internal sealed class FakeTerminalLauncher : ITerminalLauncher
{
    public List<FakeTerminalSession> Started { get; } = [];

    public Error? Failure { get; set; }

    public Task<Result<ITerminalSession>> StartAsync(TerminalStartOptions options, CancellationToken cancellationToken)
    {
        if (Failure is { } failure)
            return Task.FromResult<Result<ITerminalSession>>(failure);

        var session = new FakeTerminalSession(options);
        Started.Add(session);
        return Task.FromResult<Result<ITerminalSession>>(session);
    }
}

internal sealed class FakeClipboard : IClipboardText
{
    public string? Text { get; set; }

    public Task SetTextAsync(string text)
    {
        Text = text;
        return Task.CompletedTask;
    }

    public Task<string?> GetTextAsync() => Task.FromResult(Text);
}
internal sealed class FakeUrlLauncher : IUrlLauncher
{
    public List<Uri> Opened { get; } = [];

    public Task OpenAsync(Uri uri)
    {
        Opened.Add(uri);
        return Task.CompletedTask;
    }
}