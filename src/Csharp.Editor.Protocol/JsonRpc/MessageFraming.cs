namespace Csharp.Editor.Protocol.JsonRpc;

/// <summary>Como as mensagens são separadas no fluxo.</summary>
public enum MessageFraming
{
    /// <summary>Cabeçalho <c>Content-Length</c> antes de cada mensagem (LSP).</summary>
    ContentLength,

    /// <summary>Uma mensagem por linha (MCP sobre stdio, <c>stream-json</c>).</summary>
    Lines,
}

internal interface IMessageReader
{
    ValueTask<byte[]?> ReadAsync(CancellationToken cancellationToken);
}