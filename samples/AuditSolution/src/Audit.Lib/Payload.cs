using System.Text.Json;

namespace Audit.Lib;

public static class Payload
{
    public static string Serialize(string name) => JsonSerializer.Serialize(new { name });
}
