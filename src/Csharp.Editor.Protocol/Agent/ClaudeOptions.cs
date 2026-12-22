namespace Csharp.Editor.Protocol.Agent;

public sealed class ClaudeOptions
{
    public const string ExecutableEnvironmentVariable = "CSHARP_EDITOR_CLAUDE";

    /// <summary>Pasta do <c>claude-trace.log</c>, gravado quando o trace de protocolo está ligado.</summary>
    public required string LogsDirectory { get; init; }

    /// <summary>
    /// Comando que o Claude Code executa para falar com a IDE: o próprio executável dela em modo ponte
    /// (<see cref="AgentBridge"/>). O nome do pipe entra como último argumento.
    /// </summary>
    public required IReadOnlyList<string> BridgeCommand { get; init; }

    /// <summary>Caminho escolhido pelo usuário; nulo procura nos lugares de sempre.</summary>
    public string? ExecutablePath { get; set; }

    /// <summary>Modelo; nulo usa o padrão configurado no Claude Code.</summary>
    public string? Model { get; init; }

    /// <summary>Orientação somada ao prompt de sistema.</summary>
    public string? AdditionalInstructions { get; init; }

    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromSeconds(3);
}

public static class ClaudeCodes
{
    public const string NotFound = "claude_not_found";
    public const string NotLoggedIn = "claude_not_logged_in";
    public const string StartFailed = "claude_start_failed";
    public const string NotRunning = "claude_not_running";
}