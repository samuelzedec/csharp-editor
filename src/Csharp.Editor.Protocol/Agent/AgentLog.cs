using Microsoft.Extensions.Logging;

namespace Csharp.Editor.Protocol.Agent;

internal static partial class AgentLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Iniciando o Claude Code ({Executable}) em {WorkingDirectory}, retomando {SessionId}")]
    public static partial void Starting(ILogger logger, string executable, string workingDirectory, string? sessionId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Claude Code {Version} pronto, conversa {SessionId}")]
    public static partial void SessionStarted(ILogger logger, string? version, string sessionId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha ao iniciar o Claude Code: {Reason}")]
    public static partial void StartFailed(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Claude Code terminou sozinho (código {ExitCode})")]
    public static partial void Exited(ILogger logger, int? exitCode);

    [LoggerMessage(Level = LogLevel.Debug, Message = "stderr do Claude Code: {Line}")]
    public static partial void StandardError(ILogger logger, string line);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Linha inválida do Claude Code descartada")]
    public static partial void InvalidMessage(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha ao ler a saída do Claude Code")]
    public static partial void ReadFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha ao tratar um evento do Claude Code")]
    public static partial void HandlerFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Servidor MCP da IDE parou de aceitar conexões")]
    public static partial void AcceptFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha na ferramenta {Tool} pedida pelo Claude Code")]
    public static partial void ToolFailed(ILogger logger, Exception exception, string tool);

    [LoggerMessage(Level = LogLevel.Information, Message = "Pedido de controle ao Claude Code sem resposta: {Reason}")]
    public static partial void ControlFailed(ILogger logger, string reason);
}