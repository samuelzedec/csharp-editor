using Microsoft.Extensions.Logging;

namespace Csharp.Editor.Protocol.Roslyn;

internal static partial class RoslynLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Iniciando roslyn-language-server: {FileName} em {WorkingDirectory}")]
    public static partial void Starting(ILogger logger, string fileName, string workingDirectory);

    [LoggerMessage(Level = LogLevel.Information, Message = "Servidor inicializado: {ServerName} {ServerVersion}")]
    public static partial void Initialized(ILogger logger, string serverName, string? serverVersion);

    [LoggerMessage(Level = LogLevel.Information, Message = "Abrindo solução {SolutionPath}")]
    public static partial void OpeningSolution(ILogger logger, string solutionPath);

    [LoggerMessage(Level = LogLevel.Information, Message = "Projetos inicializados em {ElapsedMs} ms")]
    public static partial void ProjectsInitialized(ILogger logger, long elapsedMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Servidor encerrou inesperadamente (código {ExitCode})")]
    public static partial void Crashed(ILogger logger, int? exitCode);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reiniciando servidor: tentativa {Attempt} de {MaxAttempts} em {DelayMs} ms")]
    public static partial void Restarting(ILogger logger, int attempt, int maxAttempts, long delayMs);

    [LoggerMessage(Level = LogLevel.Error, Message = "Servidor não voltou após {MaxAttempts} tentativas")]
    public static partial void GaveUp(ILogger logger, int maxAttempts);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha ao iniciar o servidor: {Reason}")]
    public static partial void StartFailed(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Debug, Message = "[servidor] {Line}")]
    public static partial void ServerStandardError(ILogger logger, string line);

    [LoggerMessage(Level = LogLevel.Debug, Message = "[servidor/log] {Message}")]
    public static partial void ServerLog(ILogger logger, string message);

    [LoggerMessage(Level = LogLevel.Information, Message = "[servidor/aviso] {Message}")]
    public static partial void ServerToast(ILogger logger, string message);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha numa funcionalidade ao preparar a sessão")]
    public static partial void FeatureFailed(ILogger logger, Exception exception);
}