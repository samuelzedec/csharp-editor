namespace Csharp.Editor.Core.Testing;

public enum TestNodeKind
{
    Project,
    Namespace,
    Class,
    Method,
    Case,
}

/// <summary>
/// Nó da árvore de testes: projeto → namespace → classe → método → caso. Folhas (método sem casos,
/// ou caso) carregam o <see cref="Test"/> descoberto.
/// </summary>
/// <param name="Key">Chave estável dentro da solução, para preservar seleção e expansão.</param>
public sealed record TestNode(
    TestNodeKind Kind,
    string Key,
    string DisplayName,
    TestLocation? Location,
    DiscoveredTest? Test,
    IReadOnlyList<TestNode> Children)
{
    /// <summary>Todos os testes executáveis abaixo deste nó (ele incluído, se for folha).</summary>
    public IEnumerable<DiscoveredTest> Tests()
    {
        if (Test is not null)
            yield return Test;

        foreach (var child in Children)
        {
            foreach (var test in child.Tests())
                yield return test;
        }
    }
}

public static class TestTree
{
    /// <summary>
    /// Monta a árvore de um projeto. Namespaces e classes em ordem alfabética, métodos na ordem do
    /// arquivo (linha, depois nome) e casos na ordem da descoberta.
    /// </summary>
    public static TestNode Build(TestProject project, IReadOnlyList<DiscoveredTest> tests)
    {
        var projectKey = $"p:{project.ProjectPath}";
        var namespaces = tests
            .GroupBy(test => test.Namespace, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => BuildNamespace(projectKey, group.Key, [.. group]));

        return new TestNode(TestNodeKind.Project, projectKey, project.Name, null, null, [.. namespaces]);
    }

    private static TestNode BuildNamespace(string projectKey, string name, List<DiscoveredTest> tests)
    {
        var key = $"{projectKey}|n:{name}";
        var classes = tests
            .GroupBy(test => test.ClassName, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => BuildClass(key, group.Key, [.. group]));

        return new TestNode(TestNodeKind.Namespace, key, name.Length == 0 ? "(sem namespace)" : name, null, null, [.. classes]);
    }

    private static TestNode BuildClass(string namespaceKey, string name, List<DiscoveredTest> tests)
    {
        var key = $"{namespaceKey}|c:{name}";
        var methods = tests
            .GroupBy(test => test.MethodName, StringComparer.Ordinal)
            .Select(group => BuildMethod(key, group.Key, [.. group]))
            .OrderBy(method => method.Location?.Line ?? int.MaxValue)
            .ThenBy(method => method.DisplayName, StringComparer.Ordinal);

        return new TestNode(TestNodeKind.Class, key, name, tests.Select(test => test.Location).FirstOrDefault(location => location is not null), null, [.. methods]);
    }

    private static TestNode BuildMethod(string classKey, string name, List<DiscoveredTest> tests)
    {
        var key = $"{classKey}|m:{name}";
        var location = tests.Select(test => test.Location).FirstOrDefault(location => location is not null);
        if (tests is [{ CaseName: null } single])
            return new TestNode(TestNodeKind.Method, key, single.DisplayName, location, single, []);

        var cases = tests.Select(test => new TestNode(TestNodeKind.Case, $"{key}|t:{test.Id}", test.CaseName ?? test.DisplayName, test.Location, test, []));
        return new TestNode(TestNodeKind.Method, key, name, location, null, [.. cases]);
    }
}