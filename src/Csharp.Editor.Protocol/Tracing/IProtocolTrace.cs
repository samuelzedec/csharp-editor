namespace Csharp.Editor.Protocol.Tracing;

/// <summary>
/// Destino do trace bruto das mensagens trocadas com o servidor.
/// </summary>
public interface IProtocolTrace
{
    bool IsEnabled { get; }
    void Sent(ReadOnlySpan<byte> payload);
    void Received(ReadOnlySpan<byte> payload);
}

public sealed class NullProtocolTrace : IProtocolTrace
{
    public static readonly NullProtocolTrace Instance = new();

    private NullProtocolTrace() { }

    public bool IsEnabled => false;
    public void Sent(ReadOnlySpan<byte> payload) { }
    public void Received(ReadOnlySpan<byte> payload) { }
}
