namespace Csharp.Editor.Protocol.JsonRpc;

/// <summary>
/// Resposta a um request vindo do servidor: JSON já serializado (UTF-8) ou um erro JSON-RPC.
/// </summary>
public sealed class RequestHandlerResult
{
    private static readonly byte[] NullJson = "null"u8.ToArray();

    public ReadOnlyMemory<byte> ResultJson { get; }
    public ResponseError? Error { get; }

    private RequestHandlerResult(ReadOnlyMemory<byte> resultJson, ResponseError? error) =>
        (ResultJson, Error) = (resultJson, error);

    public static RequestHandlerResult Null { get; } = new(NullJson, null);

    public static RequestHandlerResult FromJson(ReadOnlyMemory<byte> json) => new(json, null);

    public static RequestHandlerResult Fail(int code, string message) =>
        new(ReadOnlyMemory<byte>.Empty, new ResponseError { Code = code, Message = message });
}

public delegate ValueTask<RequestHandlerResult> RequestHandler(System.Text.Json.JsonElement? parameters, CancellationToken cancellationToken);

public delegate ValueTask NotificationHandler(System.Text.Json.JsonElement? parameters, CancellationToken cancellationToken);
