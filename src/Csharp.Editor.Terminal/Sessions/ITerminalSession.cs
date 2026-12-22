using Csharp.Editor.Core.Common;
using Csharp.Editor.Terminal.Emulation;

namespace Csharp.Editor.Terminal.Sessions;

/// <summary>Como abrir um shell: programa, argumentos, pasta e tamanho inicial (já o tamanho real do painel).</summary>
public sealed record TerminalStartOptions
{
    public required string WorkingDirectory { get; init; }

    public required int Columns { get; init; }

    public required int Rows { get; init; }

    /// <summary>Shell a usar; <c>null</c> escolhe o padrão do sistema (<see cref="ShellLocator"/>).</summary>
    public string? Shell { get; init; }

    public IReadOnlyList<string>? Arguments { get; init; }

    public int Scrollback { get; init; } = 10_000;
}

/// <summary>
/// Um shell rodando num PTY com o seu emulador. A saída é lida fora da UI thread e aplicada ao
/// <see cref="Emulator"/> sob <see cref="SyncRoot"/>: quem lê a grade (o desenho) segura o mesmo lock.
/// </summary>
public interface ITerminalSession : IAsyncDisposable
{
    TerminalEmulator Emulator { get; }

    Lock SyncRoot { get; }

    string ShellName { get; }

    bool HasExited { get; }

    /// <summary>Chegou saída nova (disparado na thread de leitura, depois de aplicada ao emulador).</summary>
    event Action? OutputReceived;

    /// <summary>
    /// O shell terminou; o argumento é o código de saída, quando conhecido. Quem assina depois da saída
    /// recebe o aviso na hora, na thread de quem assinou.
    /// </summary>
    event Action<int?>? Exited;

    /// <summary>Manda bytes ao shell (teclado, colagem). Não bloqueia: a escrita vai para uma fila.</summary>
    void Write(ReadOnlySpan<byte> data);

    /// <summary>Redimensiona o emulador e o PTY.</summary>
    void Resize(int columns, int rows);
}

public interface ITerminalLauncher
{
    Task<Result<ITerminalSession>> StartAsync(TerminalStartOptions options, CancellationToken cancellationToken);
}