using System.Text.Json;

using Csharp.Editor.Core.Data;

namespace Csharp.Editor.App.Features.Database;

/// <summary>
/// Importa as conexões do OraView. Lê só o <c>connections.json</c> dele, que não tem senha; o cofre do
/// OraView nunca é lido, e a senha é pedida na primeira conexão.
/// </summary>
internal static class OraViewProfiles
{
    private const string Identifier = "dev.brunogallotte.oraview";

    /// <summary>O diretório de configuração do Tauri em cada sistema, ou nulo se não houver.</summary>
    public static string? Locate()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var directory = OperatingSystem.IsMacOS()
            ? Path.Combine(home, "Library", "Application Support", Identifier)
            : OperatingSystem.IsWindows()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Identifier)
                : Path.Combine(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } config ? config : Path.Combine(home, ".config"), Identifier);
        var file = Path.Combine(directory, "connections.json");
        return File.Exists(file) ? file : null;
    }

    public static async Task<IReadOnlyList<ConnectionProfile>> ReadAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        return Parse(document.RootElement);
    }

    /// <summary>Converte o arquivo; perfis que não dão para ler ficam de fora, sem derrubar o resto.</summary>
    public static IReadOnlyList<ConnectionProfile> Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("profiles", out var profiles) || profiles.ValueKind != JsonValueKind.Array)
            return [];

        var result = new List<ConnectionProfile>();
        foreach (var item in profiles.EnumerateArray())
        {
            if (Profile(item) is { } profile)
                result.Add(profile);
        }

        return result;
    }

    private static ConnectionProfile? Profile(JsonElement item)
    {
        if (Text(item, "id") is not { } id || Text(item, "name") is not { } name || !item.TryGetProperty("endpoint", out var endpoint))
            return null;

        string host;
        int port;
        string database;
        switch (Text(endpoint, "type"))
        {
            case "address":
                if (Text(endpoint, "host") is not { } address || Text(endpoint, "service") is not { } service)
                    return null;

                port = endpoint.TryGetProperty("port", out var number) && number.TryGetInt32(out var value) ? value : ConnectionProfile.DefaultPort(DatabaseKind.Oracle);
                if (Text(endpoint, "serviceKind") == "sid")
                    (host, port, database) = ($"(DESCRIPTION=(ADDRESS=(PROTOCOL=TCP)(HOST={address})(PORT={port}))(CONNECT_DATA=(SID={service})))", 0, service);
                else
                    (host, database) = (address, service);
                break;
            case "descriptor":
                if (Text(endpoint, "descriptor") is not { } descriptor)
                    return null;

                (host, port, database) = (descriptor, 0, string.Empty);
                break;
            default:
                return null;
        }

        var color = Text(item, "color") switch
        {
            "green" => ConnectionColor.Green,
            "yellow" => ConnectionColor.Yellow,
            "red" => ConnectionColor.Red,
            _ => ConnectionColor.None,
        };
        var access = Text(item, "accessMode") == "readOnly"
            ? AccessMode.ReadOnly
            : color == ConnectionColor.Red ? AccessMode.ConfirmWrites : AccessMode.Free;

        return new ConnectionProfile($"oraview-{id}", name, DatabaseKind.Oracle, host, port, database, Text(item, "username") ?? string.Empty)
        {
            DefaultSchema = Text(item, "defaultSchema"),
            Color = color,
            Access = access,
        };
    }

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;
}