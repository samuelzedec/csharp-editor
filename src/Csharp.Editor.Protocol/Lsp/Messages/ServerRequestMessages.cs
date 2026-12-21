using System.Text.Json;

namespace Csharp.Editor.Protocol.Lsp.Messages;

public sealed class ConfigurationParams
{
    public IReadOnlyList<ConfigurationItem> Items { get; init; } = [];
}

public sealed class ConfigurationItem
{
    public string? ScopeUri { get; init; }
    public string? Section { get; init; }
}

public sealed class RegistrationParams
{
    public IReadOnlyList<Registration> Registrations { get; init; } = [];
}

public sealed class Registration
{
    public string Id { get; init; } = string.Empty;
    public string Method { get; init; } = string.Empty;
    public JsonElement? RegisterOptions { get; init; }
}

public sealed class ShowMessageRequestParams
{
    public int Type { get; init; }
    public string Message { get; init; } = string.Empty;
}

public sealed class ShowMessageParams
{
    public int Type { get; init; }
    public string Message { get; init; } = string.Empty;
}

public sealed class LogMessageParams
{
    public int Type { get; init; }
    public string Message { get; init; } = string.Empty;
}
/// <summary><c>client/unregisterCapability</c>; o campo se chama <c>unregisterations</c> na spec do LSP (sic).</summary>
public sealed class UnregistrationParams
{
    public IReadOnlyList<Unregistration> Unregisterations { get; init; } = [];
}

public sealed class Unregistration
{
    public string Id { get; init; } = string.Empty;
    public string Method { get; init; } = string.Empty;
}