using System.Globalization;
using System.Text.Json;

using Csharp.Editor.Core.Testing;

namespace Csharp.Editor.Testing.VSTest;

/// <summary>
/// Converte o <c>TestCase</c> e o <c>TestResult</c> do VSTest para o modelo do <c>Core</c>. Cada adaptador
/// preenche propriedades diferentes: xUnit e MSTest mandam <c>TestCase.ManagedType</c>/<c>ManagedMethod</c>,
/// o NUnit manda <c>NUnit.ClassName</c>/<c>MethodName</c>; sem nenhuma delas, vale o nome completo.
/// </summary>
internal static class VSTestCaseMapper
{
    private enum VSTestOutcome
    {
        None = 0,
        Passed = 1,
        Failed = 2,
        Skipped = 3,
        NotFound = 4,
    }

    public static DiscoveredTest? ToDiscovered(JsonElement testCase, string projectPath)
    {
        if (String(testCase, "Id") is not { } id || String(testCase, "FullyQualifiedName") is not { } fullyQualifiedName)
            return null;

        var properties = Properties(testCase);
        var withoutArguments = fullyQualifiedName.Split('(', 2)[0];
        var lastDot = withoutArguments.LastIndexOf('.');
        var type = Property(properties, "TestCase.ManagedType") ?? Property(properties, "NUnit.ClassName") ?? (lastDot > 0 ? withoutArguments[..lastDot] : string.Empty);
        var method = Property(properties, "TestCase.ManagedMethod") ?? Property(properties, "NUnit.MethodName") ?? withoutArguments[(lastDot + 1)..];
        var parenthesis = method.IndexOf('(', StringComparison.Ordinal);
        var methodName = parenthesis >= 0 ? method[..parenthesis] : method;

        // O xUnit v2 põe o tipo na frente do nome; o painel mostra a partir do método, como o Rider.
        var displayName = String(testCase, "DisplayName") ?? fullyQualifiedName;
        var shortName = type.Length > 0 && displayName.StartsWith(type + ".", StringComparison.Ordinal) ? displayName[(type.Length + 1)..] : displayName;
        var parameterized = (parenthesis >= 0 && method.Length > parenthesis + 2)
            || shortName.StartsWith(methodName + "(", StringComparison.Ordinal)
            || shortName.StartsWith(methodName + " (", StringComparison.Ordinal);

        var lastTypeDot = type.LastIndexOf('.');
        TestLocation? location = String(testCase, "CodeFilePath") is { Length: > 0 } file && Int(testCase, "LineNumber") is int line && line > 0 ? new TestLocation(file, line) : null;

        return new DiscoveredTest(
            id,
            projectPath,
            type.Length > 0 ? $"{type}.{methodName}" : methodName,
            shortName,
            lastTypeDot > 0 ? type[..lastTypeDot] : string.Empty,
            type[(lastTypeDot + 1)..],
            methodName,
            parameterized ? shortName : null,
            location,
            Traits(properties));
    }

    public static TestCaseResult? ToResult(JsonElement testResult)
    {
        if (!testResult.TryGetProperty("TestCase", out var testCase) || String(testCase, "Id") is not { } id)
            return null;

        var outcome = (VSTestOutcome)(Int(testResult, "Outcome") ?? 0) switch
        {
            VSTestOutcome.Passed => TestOutcome.Passed,
            VSTestOutcome.Failed or VSTestOutcome.NotFound => TestOutcome.Failed,
            VSTestOutcome.Skipped => TestOutcome.Skipped,
            _ => TestOutcome.NotRun,
        };
        TimeSpan? duration = String(testResult, "Duration") is { } text && TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;

        return new TestCaseResult(id, outcome, duration, Output(testResult), String(testResult, "ErrorMessage"), String(testResult, "ErrorStackTrace"));
    }

    /// <summary>O id de um caso que está rodando agora (<c>ActiveTests</c> do <c>StatsChange</c>).</summary>
    public static string? IdOf(JsonElement testCase) => String(testCase, "Id");

    private static string? Output(JsonElement testResult)
    {
        if (!testResult.TryGetProperty("Messages", out var messages) || messages.ValueKind != JsonValueKind.Array)
            return null;

        var text = string.Join('\n', messages.EnumerateArray()
            .Where(message => String(message, "Category") is "StdOutMsgs" or "StdErrMsgs")
            .Select(message => String(message, "Text")?.TrimEnd('\n', '\r'))
            .Where(line => !string.IsNullOrEmpty(line)));
        return text.Length > 0 ? text : null;
    }

    private static Dictionary<string, JsonElement> Properties(JsonElement testCase)
    {
        Dictionary<string, JsonElement> properties = new(StringComparer.Ordinal);
        if (!testCase.TryGetProperty("Properties", out var array) || array.ValueKind != JsonValueKind.Array)
            return properties;

        foreach (var property in array.EnumerateArray())
        {
            if (property.TryGetProperty("Key", out var key) && String(key, "Id") is { } name && property.TryGetProperty("Value", out var value))
                properties[name] = value;
        }

        return properties;
    }

    private static string? Property(Dictionary<string, JsonElement> properties, string name) =>
        properties.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    private static List<TestTrait> Traits(Dictionary<string, JsonElement> properties)
    {
        if (!properties.TryGetValue("TestObject.Traits", out var traits) || traits.ValueKind != JsonValueKind.Array)
            return [];

        return [.. traits.EnumerateArray()
            .Select(trait => (Key: String(trait, "Key"), Value: String(trait, "Value")))
            .Where(trait => trait.Key is not null)
            .Select(trait => new TestTrait(trait.Key!, trait.Value ?? string.Empty))];
    }

    private static string? String(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? Int(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;
}