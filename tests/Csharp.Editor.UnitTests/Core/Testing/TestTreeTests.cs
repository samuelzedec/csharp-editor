using Csharp.Editor.Core.Testing;

namespace Csharp.Editor.UnitTests.Core.Testing;

public sealed class TestTreeTests
{
    private static readonly TestProject Project = new("/repo/tests/Calc.Tests/Calc.Tests.csproj", "Calc.Tests", "/repo/bin/Calc.Tests.dll", TestPlatform.VSTest);

    private static DiscoveredTest Test(string id, string ns, string type, string method, int line, string? caseName = null, string? display = null) =>
        new(id, Project.ProjectPath, $"{ns}.{type}.{method}", display ?? caseName ?? method, ns, type, method, caseName,
            new TestLocation($"/repo/tests/Calc.Tests/{type}.cs", line), []);

    [Fact(DisplayName = "Deve montar projeto, namespace, classe e método, com os casos parametrizados como filhos")]
    [Trait("Category", "Success")]
    public void Build_WithParameterizedCases_ShouldNestCasesUnderMethod()
    {
        // Arrange
        DiscoveredTest[] tests =
        [
            Test("1", "Calc.Tests", "CalculadoraTests", "Somar", 8),
            Test("2", "Calc.Tests", "CalculadoraTests", "Casos", 12, "Casos(a: 1)"),
            Test("3", "Calc.Tests", "CalculadoraTests", "Casos", 12, "Casos(a: 2)"),
        ];

        // Act
        var root = TestTree.Build(Project, tests);

        // Assert
        root.Kind.ShouldBe(TestNodeKind.Project);
        root.DisplayName.ShouldBe("Calc.Tests");
        var type = root.Children.ShouldHaveSingleItem().Children.ShouldHaveSingleItem();
        type.DisplayName.ShouldBe("CalculadoraTests");
        type.Children.Select(method => (method.Kind, method.DisplayName, method.Test?.Id)).ShouldBe(
        [
            (TestNodeKind.Method, "Somar", "1"),
            (TestNodeKind.Method, "Casos", null),
        ]);
        type.Children[1].Children.Select(item => (item.Kind, item.DisplayName)).ShouldBe(
        [
            (TestNodeKind.Case, "Casos(a: 1)"),
            (TestNodeKind.Case, "Casos(a: 2)"),
        ]);
        root.Tests().Select(test => test.Id).ShouldBe(["1", "2", "3"]);
    }

    [Fact(DisplayName = "Deve ordenar os métodos pela linha do arquivo e as classes pelo nome")]
    [Trait("Category", "Success")]
    public void Build_UnorderedTests_ShouldSortClassesByNameAndMethodsByLine()
    {
        // Arrange
        DiscoveredTest[] tests =
        [
            Test("1", "Calc", "Zeta", "Depois", 20),
            Test("2", "Calc", "Zeta", "Antes", 5),
            Test("3", "Calc", "Alfa", "Unico", 3),
        ];

        // Act
        var root = TestTree.Build(Project, tests);

        // Assert
        var classes = root.Children.ShouldHaveSingleItem().Children;
        classes.Select(type => type.DisplayName).ShouldBe(["Alfa", "Zeta"]);
        classes[1].Children.Select(method => method.DisplayName).ShouldBe(["Antes", "Depois"]);
    }

    [Fact(DisplayName = "Deve mostrar o DisplayName do framework no método e manter um caso sozinho como filho")]
    [Trait("Category", "Success")]
    public void Build_DisplayNameAndSingleCase_ShouldRespectNames()
    {
        // Arrange
        DiscoveredTest[] tests =
        [
            Test("1", "Calc", "Tipo", "Somar", 4, display: "Deve somar dois números"),
            Test("2", "Calc", "Tipo", "Caso", 9, "Caso(1)"),
        ];

        // Act
        var root = TestTree.Build(Project, tests);

        // Assert
        var methods = root.Children.ShouldHaveSingleItem().Children.ShouldHaveSingleItem().Children;
        methods[0].DisplayName.ShouldBe("Deve somar dois números");
        methods[1].Test.ShouldBeNull();
        methods[1].Children.ShouldHaveSingleItem().DisplayName.ShouldBe("Caso(1)");
    }

    [Fact(DisplayName = "Deve gerar chaves estáveis e diferentes para nós de mesmo nome em projetos diferentes")]
    [Trait("Category", "Success")]
    public void Build_SameNamesInTwoProjects_ShouldKeepKeysDistinct()
    {
        // Arrange
        var other = Project with { ProjectPath = "/repo/tests/Outro/Outro.csproj", Name = "Outro" };
        DiscoveredTest[] tests = [Test("1", "Calc", "Tipo", "Somar", 4)];

        // Act
        var first = TestTree.Build(Project, tests);
        var again = TestTree.Build(Project, tests);
        var second = TestTree.Build(other, tests);

        // Assert
        Leaf(first).Key.ShouldBe(Leaf(again).Key);
        Leaf(first).Key.ShouldNotBe(Leaf(second).Key);
    }

    private static TestNode Leaf(TestNode node) => node.Children.Count == 0 ? node : Leaf(node.Children[0]);
}