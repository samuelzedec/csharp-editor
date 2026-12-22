using System.Text;

using Csharp.Editor.Core.Common;

namespace Csharp.Editor.Core.Data;

/// <summary>
/// O que deu para tirar de uma connection string colada. A senha vem separada: quem chama manda para o
/// cofre e nunca para o perfil (ADR-0023).
/// </summary>
public sealed record ParsedConnection(DatabaseKind Kind, string Host, int Port, string Database, string Username)
{
    public string? Password { get; init; }

    public string? DefaultSchema { get; init; }

    /// <summary>Chaves que o perfil não tem campo próprio, no formato <c>Chave=valor;</c>, sem senha.</summary>
    public string? Options { get; init; }
}

/// <summary>
/// Lê connection strings de ADO.NET (<c>Host=…;Username=…</c>, <c>User Id=…;Data Source=…</c>), URLs
/// (<c>postgres://user:senha@host/banco</c>), JDBC e o EZConnect do Oracle (<c>host:1521/servico</c>).
/// </summary>
public static class ConnectionStrings
{
    private static readonly string[] HostKeys = ["host", "server", "address", "addr", "networkaddress"];
    private static readonly string[] DatabaseKeys = ["database", "initialcatalog", "db"];
    private static readonly string[] UserKeys = ["username", "userid", "user", "uid", "userName"];
    private static readonly string[] PasswordKeys = ["password", "pwd", "passwd"];
    private static readonly string[] SchemaKeys = ["searchpath", "currentschema", "schema"];

    public static Result<ParsedConnection> Parse(string text, DatabaseKind? hint = null)
    {
        var value = text.Trim();
        if (value.Length == 0)
            return Error.Validation("Cole uma connection string.", DataCodes.InvalidRequest);

        if (value.StartsWith("jdbc:", StringComparison.OrdinalIgnoreCase))
            return Jdbc(value[5..]);

        if (value.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
            return Url(value);

        if (value.Contains('=', StringComparison.Ordinal))
            return KeyValues(value, hint);

        return EasyConnect(value) is { } oracle
            ? oracle
            : Error.Validation("Não reconheci o formato. Use Chave=valor;…, uma URL postgres:// ou host:porta/serviço.", DataCodes.InvalidRequest);
    }

    private static Result<ParsedConnection> KeyValues(string text, DatabaseKind? hint)
    {
        var pairs = Pairs(text);
        if (pairs.Count == 0)
            return Error.Validation("Não encontrei nenhuma Chave=valor na connection string.", DataCodes.InvalidRequest);

        var used = new HashSet<string>(StringComparer.Ordinal);
        string? Take(string[] keys)
        {
            foreach (var key in keys)
            {
                var normalized = Normalize(key);
                if (pairs.FirstOrDefault(pair => pair.Key == normalized) is { Value: var found } && found is not null)
                {
                    used.Add(normalized);
                    return found;
                }
            }

            return null;
        }

        var dataSource = Take(["datasource", "dsn", "tns"]);
        var host = Take(HostKeys);
        var portText = Take(["port"]);
        var database = Take(DatabaseKeys);
        var user = Take(UserKeys);
        var password = Take(PasswordKeys);
        var schema = Take(SchemaKeys);
        var kind = hint ?? (dataSource is not null && host is null ? DatabaseKind.Oracle : DatabaseKind.PostgreSql);
        var options = Options(pairs, used);

        if (kind == DatabaseKind.Oracle)
        {
            var target = dataSource ?? (host is null ? null : portText is null ? $"{host}/{database}" : $"{host}:{portText}/{database}");
            if (target is null || EasyConnect(target) is not { } parsed)
                return Error.Validation("Faltou o Data Source (host:porta/serviço ou um descritor).", DataCodes.InvalidRequest);

            return parsed with { Username = user ?? string.Empty, Password = password, DefaultSchema = schema, Options = options };
        }

        if (host is null && dataSource is not null)
            host = dataSource;

        if (host is null)
            return Error.Validation("Faltou o Host.", DataCodes.InvalidRequest);

        var port = int.TryParse(portText, out var number) && number > 0 ? number : ConnectionProfile.DefaultPort(DatabaseKind.PostgreSql);
        if (host.LastIndexOf(':') is var colon and > 0 && portText is null && int.TryParse(host[(colon + 1)..], out var inline))
            (host, port) = (host[..colon], inline);

        return new ParsedConnection(DatabaseKind.PostgreSql, host, port, database ?? string.Empty, user ?? string.Empty)
        {
            Password = password,
            DefaultSchema = FirstSchema(schema),
            Options = options,
        };
    }

    private static Result<ParsedConnection> Url(string text)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Host.Length == 0)
            return Error.Validation("URL de conexão inválida.", DataCodes.InvalidRequest);

        var (user, password) = UserInfo(uri.UserInfo);
        var database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
        string? schema = null;
        var options = new List<string>();
        foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = part.IndexOf('=');
            var key = Uri.UnescapeDataString(equals < 0 ? part : part[..equals]);
            var value = equals < 0 ? string.Empty : Uri.UnescapeDataString(part[(equals + 1)..]);
            switch (Normalize(key))
            {
                case "sslmode":
                    options.Add($"SSL Mode={Capitalize(value)}");
                    break;
                case "currentschema" or "searchpath":
                    schema = FirstSchema(value);
                    break;
                case "options" when value.IndexOf("search_path=", StringComparison.Ordinal) is var at and >= 0:
                    schema = FirstSchema(value[(at + "search_path=".Length)..].Split(' ')[0]);
                    break;
                case "password" or "user":
                    break;
                default:
                    options.Add($"{key}={value}");
                    break;
            }
        }

        return new ParsedConnection(DatabaseKind.PostgreSql, uri.Host, uri.Port > 0 ? uri.Port : 5432, database, user)
        {
            Password = password,
            DefaultSchema = schema,
            Options = options.Count == 0 ? null : string.Join(';', options),
        };
    }

    private static Result<ParsedConnection> Jdbc(string text)
    {
        if (text.StartsWith("postgresql:", StringComparison.OrdinalIgnoreCase))
            return Url("postgresql:" + text["postgresql:".Length..]);

        const string thin = "oracle:thin:";
        if (text.StartsWith(thin, StringComparison.OrdinalIgnoreCase))
        {
            var target = text[thin.Length..];
            var at = target.IndexOf('@');
            var (user, password) = at > 0 ? UserInfo(target[..at]) : (string.Empty, (string?)null);
            target = target[(at + 1)..].TrimStart('/');
            return EasyConnect(target) is { } parsed
                ? parsed with { Username = user, Password = password }
                : Error.Validation("URL JDBC do Oracle sem host e serviço.", DataCodes.InvalidRequest);
        }

        return Error.Validation("Só JDBC de PostgreSQL e Oracle (thin).", DataCodes.InvalidRequest);
    }

    /// <summary><c>host[:porta]/serviço</c>, <c>host:porta:SID</c> ou um descritor <c>(DESCRIPTION=…)</c>.</summary>
    private static ParsedConnection? EasyConnect(string text)
    {
        var value = text.Trim().TrimStart('/');
        if (value.StartsWith('('))
        {
            var service = Descriptor(value, "SERVICE_NAME") ?? Descriptor(value, "SID") ?? string.Empty;
            return new ParsedConnection(DatabaseKind.Oracle, value, 0, service, string.Empty);
        }

        var slash = value.IndexOf('/');
        if (slash > 0)
        {
            var address = value[..slash];
            var service = value[(slash + 1)..];
            var colon = address.LastIndexOf(':');
            var port = colon > 0 && int.TryParse(address[(colon + 1)..], out var number) ? number : ConnectionProfile.DefaultPort(DatabaseKind.Oracle);
            var host = colon > 0 ? address[..colon] : address;
            return host.Length == 0 || service.Length == 0 ? null : new ParsedConnection(DatabaseKind.Oracle, host, port, service, string.Empty);
        }

        var parts = value.Split(':');
        if (parts is [var sidHost, var sidPort, var sid] && int.TryParse(sidPort, out var portNumber) && sidHost.Length > 0 && sid.Length > 0)
        {
            var descriptor = $"(DESCRIPTION=(ADDRESS=(PROTOCOL=TCP)(HOST={sidHost})(PORT={portNumber}))(CONNECT_DATA=(SID={sid})))";
            return new ParsedConnection(DatabaseKind.Oracle, descriptor, 0, sid, string.Empty);
        }

        return null;
    }

    private static string? Descriptor(string descriptor, string key)
    {
        var start = descriptor.IndexOf($"({key}=", StringComparison.OrdinalIgnoreCase);
        if (start < 0)
            return null;

        start += key.Length + 2;
        var end = descriptor.IndexOf(')', start);
        return end < 0 ? null : descriptor[start..end].Trim();
    }

    private static (string User, string? Password) UserInfo(string info)
    {
        if (info.Length == 0)
            return (string.Empty, null);

        var separator = info.IndexOfAny([':', '/']);
        return separator < 0
            ? (Uri.UnescapeDataString(info), null)
            : (Uri.UnescapeDataString(info[..separator]), Uri.UnescapeDataString(info[(separator + 1)..]));
    }

    private static string? FirstSchema(string? searchPath) =>
        searchPath?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(schema => schema.Trim('"'))
            .FirstOrDefault(schema => schema.Length > 0 && schema != "$user");

    private static string? Options(List<Pair> pairs, HashSet<string> used)
    {
        var rest = pairs
            .Where(pair => !used.Contains(pair.Key) && !PasswordKeys.Contains(pair.Key))
            .Select(pair => $"{pair.Original}={pair.Value}")
            .ToList();
        return rest.Count == 0 ? null : string.Join(';', rest);
    }

    private static string Normalize(string key) => key.Replace(" ", string.Empty, StringComparison.Ordinal).Replace("_", string.Empty, StringComparison.Ordinal).ToLowerInvariant();

    private static string Capitalize(string value) => value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..];

    private readonly record struct Pair(string Key, string? Value, string Original);

    /// <summary>Separa <c>Chave=valor;</c>, com valores entre aspas simples ou duplas.</summary>
    private static List<Pair> Pairs(string text)
    {
        var pairs = new List<Pair>();
        var index = 0;
        while (index < text.Length)
        {
            var equals = text.IndexOf('=', index);
            if (equals < 0)
                break;

            var key = text[index..equals].Trim().TrimStart(';').Trim();
            index = equals + 1;
            while (index < text.Length && text[index] == ' ')
                index++;

            var value = new StringBuilder();
            if (index < text.Length && text[index] is '"' or '\'')
            {
                var quote = text[index++];
                while (index < text.Length)
                {
                    if (text[index] == quote && index + 1 < text.Length && text[index + 1] == quote)
                    {
                        value.Append(quote);
                        index += 2;
                        continue;
                    }

                    if (text[index] == quote)
                    {
                        index++;
                        break;
                    }

                    value.Append(text[index++]);
                }

                var next = text.IndexOf(';', index);
                index = next < 0 ? text.Length : next + 1;
            }
            else
            {
                var depth = 0;
                while (index < text.Length && (text[index] != ';' || depth > 0))
                {
                    depth += text[index] switch { '(' => 1, ')' => -1, _ => 0 };
                    value.Append(text[index++]);
                }

                index++;
            }

            if (key.Length > 0)
                pairs.Add(new(Normalize(key), value.ToString().Trim(), key));
        }

        return pairs;
    }
}