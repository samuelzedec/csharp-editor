using Microsoft.Extensions.Logging;

namespace Csharp.Editor.Protocol.JsonRpc;

internal static partial class JsonRpcLog
{
    [LoggerMessage(Level = LogLevel.Debug, Message = "Request {Method} ({Id}) cancelado pelo cliente")]
    public static partial void RequestCancelled(ILogger logger, string method, JsonRpcId id);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Request do servidor sem handler: {Method}")]
    public static partial void UnknownServerRequest(ILogger logger, string method);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Notificação do servidor sem handler: {Method}")]
    public static partial void UnknownNotification(ILogger logger, string method);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Resposta para id desconhecido {Id} descartada")]
    public static partial void UnknownResponse(ILogger logger, JsonRpcId id);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha no handler de {Method}")]
    public static partial void HandlerFailed(ILogger logger, Exception exception, string method);

    [LoggerMessage(Level = LogLevel.Error, Message = "Loop de leitura JSON-RPC encerrado por falha")]
    public static partial void ReadLoopFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Mensagem JSON-RPC inválida descartada")]
    public static partial void InvalidMessage(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falha ao enviar $/cancelRequest para {Id}")]
    public static partial void CancelSendFailed(ILogger logger, Exception exception, JsonRpcId id);
}
