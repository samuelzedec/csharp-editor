using Csharp.Editor.Protocol.Lsp.Messages;

namespace Csharp.Editor.Protocol.Lsp.Client;

/// <summary>Feature que atende registros dinâmicos do servidor (<c>client/registerCapability</c>).</summary>
public interface ICapabilityRegistrationHandler
{
    void OnRegistrations(RegistrationParams registrations);

    void OnUnregistrations(UnregistrationParams unregistrations);
}