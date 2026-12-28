using System.Diagnostics;
using System.Threading.Channels;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Terminal.Emulation;

using Porta.Pty;

namespace Csharp.Editor.Terminal.Sessions;

/// <summary>Abre shells em PTY com <c>Porta.Pty</c> (ADR-0014).</summary>
public sealed class PtyTerminalLauncher : ITerminalLauncher
{
    public async Task<Result<ITerminalSession>> StartAsync(TerminalStartOptions options, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(options.WorkingDirectory))
            return Error.NotFound($"Pasta não encontrada: {options.WorkingDirectory}", "terminal_directory_not_found");

        var (defaultShell, defaultArguments) = ShellLocator.ForCurrentSystem();
        var shell = options.Shell ?? defaultShell;
        var arguments = options.Shell is null ? defaultArguments : options.Arguments ?? [];
        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["TERM"] = "xterm-256color",
            ["COLORTERM"] = "truecolor",
            ["TERM_PROGRAM"] = "Csharp.Editor",
        };
        foreach (var (name, value) in options.Environment ?? new Dictionary<string, string>())
            environment[name] = value;

        IPtyConnection pty;
        try
        {
            pty = await PtyProvider.SpawnAsync(
                new PtyOptions
                {
                    Name = "Csharp.Editor",
                    App = shell,
                    CommandLine = [.. arguments],
                    Cwd = options.WorkingDirectory,
                    Cols = Math.Max(2, options.Columns),
                    Rows = Math.Max(1, options.Rows),
                    Environment = environment,
                },
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Error.Unavailable($"Não foi possível abrir o shell {shell}: {exception.Message}", "terminal_spawn_failed");
        }

        var session = new PtyTerminalSession(pty, Path.GetFileNameWithoutExtension(shell), options);
        session.Start();
        return session;
    }
}

internal sealed class PtyTerminalSession : ITerminalSession
{
    private readonly IPtyConnection _pty;
    private readonly Channel<byte[]> _input = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _stop = new();
    private Task _reader = Task.CompletedTask;
    private Task _writer = Task.CompletedTask;
    private const int ExitCodeWaitMilliseconds = 2000;

    private readonly Lock _exitLock = new();
    private Action<int?>? _exitedHandlers;
    private int? _exitCode;
    private int _exited;
    private int _disposed;

    public PtyTerminalSession(IPtyConnection pty, string shellName, TerminalStartOptions options)
    {
        _pty = pty;
        ShellName = shellName;
        Emulator = new TerminalEmulator(options.Columns, options.Rows, options.Scrollback);
        Emulator.Reply += reply => _input.Writer.TryWrite(reply);
        pty.ProcessExited += (_, e) => OnExited(e.ExitCode);
    }

    public TerminalEmulator Emulator { get; }

    public Lock SyncRoot { get; } = new();

    public string ShellName { get; }

    public bool HasExited => Volatile.Read(ref _exited) == 1;

    public int ProcessId => _pty.Pid;

    public event Action? OutputReceived;

    public event Action<int?>? Exited
    {
        add
        {
            // Quem assina depois que o shell já saiu (ex.: "exit 7" rápido) recebe o aviso na hora.
            lock (_exitLock)
            {
                if (!HasExited)
                {
                    _exitedHandlers += value;
                    return;
                }
            }

            value?.Invoke(_exitCode);
        }

        remove
        {
            lock (_exitLock)
                _exitedHandlers -= value;
        }
    }

    internal void Start()
    {
        _reader = Task.Run(ReadLoopAsync);
        _writer = Task.Run(WriteLoopAsync);
    }

    public void Write(ReadOnlySpan<byte> data)
    {
        if (data.Length > 0 && !HasExited)
            _input.Writer.TryWrite(data.ToArray());
    }

    public void Resize(int columns, int rows)
    {
        columns = Math.Max(2, columns);
        rows = Math.Max(1, rows);
        lock (SyncRoot)
        {
            if (columns == Emulator.Columns && rows == Emulator.Rows)
                return;

            Emulator.Resize(columns, rows);
        }

        if (!HasExited)
        {
            try
            {
                _pty.Resize(columns, rows);
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException or ObjectDisposedException)
            {
            }
        }

        OutputReceived?.Invoke();
    }

    private async Task ReadLoopAsync()
    {
        var buffer = new byte[64 * 1024];
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var read = await _pty.ReaderStream.ReadAsync(buffer, _stop.Token);
                if (read <= 0)
                    break;

                lock (SyncRoot)
                    Emulator.Feed(buffer.AsSpan(0, read));

                OutputReceived?.Invoke();
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException)
        {
        }

        // O fim da leitura costuma chegar antes de o processo ser recolhido: espera um pouco pelo
        // código, aqui na thread de leitura e fora do lock (o ProcessExited, se vier antes, ganha).
        OnExited(_stop.IsCancellationRequested || HasExited ? null : TryExitCode(ExitCodeWaitMilliseconds));
    }

    private async Task WriteLoopAsync()
    {
        try
        {
            await foreach (var data in _input.Reader.ReadAllAsync(_stop.Token))
            {
                await _pty.WriterStream.WriteAsync(data, _stop.Token);
                await _pty.WriterStream.FlushAsync(_stop.Token);
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
    }

    private void OnExited(int? code)
    {
        Action<int?>? handlers;
        lock (_exitLock)
        {
            if (HasExited)
                return;

            _exitCode = code ?? TryExitCode();
            Volatile.Write(ref _exited, 1);
            handlers = _exitedHandlers;
            _exitedHandlers = null;
        }

        _input.Writer.TryComplete();
        handlers?.Invoke(_exitCode);
    }

    private int? TryExitCode(int waitMilliseconds = 0)
    {
        try
        {
            return _pty.WaitForExit(waitMilliseconds) ? _pty.ExitCode : null;
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException)
        {
            return null;
        }
    }

    public async Task TerminateAsync()
    {
        if (!HasExited && Volatile.Read(ref _disposed) == 0)
            await Task.Run(KillTree);
    }

    /// <summary>Encerra a árvore de processos do shell (o que estiver rodando nele junto) e o PTY.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;

        if (!HasExited)
            await Task.Run(KillTree);

        _input.Writer.TryComplete();
        await _stop.CancelAsync();
        _pty.Dispose();
        await Task.WhenAll(_reader, _writer).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _stop.Dispose();
    }

    private void KillTree()
    {
        try
        {
            using var process = Process.GetProcessById(_pty.Pid);
            process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
        }

        try
        {
            _pty.Kill();
            _pty.WaitForExit(2000);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or ObjectDisposedException)
        {
        }
    }
}