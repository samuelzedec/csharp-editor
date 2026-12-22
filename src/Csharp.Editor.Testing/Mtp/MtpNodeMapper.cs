using System.Text.Json;

using Csharp.Editor.Core.Testing;

namespace Csharp.Editor.Testing.Mtp;

/// <summary>
/// Converte os nós de teste do modo servidor do MTP (<c>testing/testUpdates/tests</c>) para o modelo
/// do <c>Core</c>. As chaves seguem o protocolo 1.0 (<c>location.type</c>, <c>execution-state</c>…).
/// </summary>
internal static class MtpNodeMapper
{
    /// <summary>Teste descoberto, ou <see langword="null"/> se o nó não for um teste (grupo).</summary>
    public static DiscoveredTest? ToDiscovered(JsonElement node, string projectPath)
    {
        if (String(node, "uid") is not { } uid || String(node, "node-type") is { } kind && kind != "action")
            return null;

        var displayName = String(node, "display-name") ?? uid;
        var type = String(node, "location.type") ?? string.Empty;
        var (ns, className) = SplitType(type);
        var method = String(node, "location.method") ?? displayName;
        var parenthesis = method.IndexOf('(', StringComparison.Ordinal);
        var methodName = parenthesis >= 0 ? method[..parenthesis] : method;
        var parameterized = parenthesis >= 0 && method.Length > parenthesis + 2;

        // O xUnit põe o tipo na frente do nome; o painel mostra como o Rider, a partir do método.
        var shortName = type.Length > 0 && displayName.StartsWith(type + ".", StringComparison.Ordinal) ? displayName[(type.Length + 1)..] : displayName;
        TestLocation? location = String(node, "location.file") is { } file && Int(node, "location.line-start") is { } line ? new TestLocation(file, line) : null;

        return new DiscoveredTest(
            uid,
            projectPath,
            type.Length > 0 ? $"{type}.{methodName}" : methodName,
            shortName,
            ns,
            className,
            methodName,
            parameterized ? shortName : null,
            location,
            Traits(node));
    }

    /// <summary>Mudança de estado de um teste, ou <see langword="null"/> se o nó só foi descoberto.</summary>
    public static TestCaseResult? ToResult(JsonElement node)
    {
        if (String(node, "uid") is not { } uid || Outcome(String(node, "execution-state")) is not { } outcome)
            return null;

        TimeSpan? duration = node.TryGetProperty("time.duration-ms", out var ms) && ms.ValueKind == JsonValueKind.Number ? TimeSpan.FromMilliseconds(ms.GetDouble()) : null;
        var output = string.Join('\n', new[] { String(node, "standardOutput"), String(node, "standardError") }.Where(text => !string.IsNullOrEmpty(text)));

        return new TestCaseResult(uid, outcome, duration, output.Length > 0 ? output : null, String(node, "error.message"), String(node, "error.stacktrace"));
    }

    private static TestOutcome? Outcome(string? state) => state switch
    {
        "in-progress" => TestOutcome.Running,
        "passed" => TestOutcome.Passed,
        "failed" or "error" or "timed-out" => TestOutcome.Failed,
        "skipped" => TestOutcome.Skipped,
        "canceled" => TestOutcome.Cancelled,
        _ => null,
    };

    private static (string Namespace, string ClassName) SplitType(string type)
    {
        var dot = type.LastIndexOf('.');
        return dot < 0 ? (string.Empty, type) : (type[..dot], type[(dot + 1)..]);
    }

    private static List<TestTrait> Traits(JsonElement node)
    {
        if (!node.TryGetProperty("traits", out var traits) || traits.ValueKind != JsonValueKind.Array)
            return [];

        return [.. traits.EnumerateArray()
            .Where(trait => trait.ValueKind == JsonValueKind.Object)
            .Select(trait => (Key: String(trait, "key"), Value: String(trait, "value")))
            .Where(trait => trait.Key is not null)
            .Select(trait => new TestTrait(trait.Key!, trait.Value ?? string.Empty))];
    }

    private static string? String(JsonElement node, string name) =>
        node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? Int(JsonElement node, string name) =>
        node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;
}