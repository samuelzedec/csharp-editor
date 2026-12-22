using System.Text.Json;

using Csharp.Editor.Core.Testing;
using Csharp.Editor.Testing.Mtp;

namespace Csharp.Editor.UnitTests.Testing;

public sealed class MtpNodeMapperTests
{
    private static JsonElement Node(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact(DisplayName = "Deve tirar namespace, classe e método do nó e mostrar o nome sem o tipo na frente")]
    [Trait("Category", "Success")]
    public void ToDiscovered_SimpleTest_ShouldMapLocationAndShortName()
    {
        // Arrange
        var node = Node("""
            {"uid":"u1","display-name":"Calc.Tests.CalculadoraTests.Somar","location.file":"/s/CalculadoraTests.cs","location.line-start":7,
             "location.type":"Calc.Tests.CalculadoraTests","location.method":"Somar","node-type":"action","execution-state":"discovered",
             "traits":[{"key":"Category","value":"Success"}]}
            """);

        // Act
        var test = MtpNodeMapper.ToDiscovered(node, "/s/Calc.Tests.csproj").ShouldNotBeNull();

        // Assert
        (test.Id, test.Namespace, test.ClassName, test.MethodName, test.DisplayName, test.CaseName).ShouldBe(("u1", "Calc.Tests", "CalculadoraTests", "Somar", "Somar", null));
        test.FullyQualifiedName.ShouldBe("Calc.Tests.CalculadoraTests.Somar");
        test.Location.ShouldBe(new TestLocation("/s/CalculadoraTests.cs", 7));
        test.Traits.ShouldBe([new TestTrait("Category", "Success")]);
    }

    [Fact(DisplayName = "Deve marcar como caso o teste cujo método tem parâmetros")]
    [Trait("Category", "Success")]
    public void ToDiscovered_TheoryCase_ShouldSetCaseName()
    {
        // Arrange
        var node = Node("""
            {"uid":"u2","display-name":"Calc.Tests.CalculadoraTests.Casos(a: 1)","location.type":"Calc.Tests.CalculadoraTests",
             "location.method":"Casos(System.Int32)","node-type":"action"}
            """);

        // Act
        var test = MtpNodeMapper.ToDiscovered(node, "/s/Calc.Tests.csproj").ShouldNotBeNull();

        // Assert
        (test.MethodName, test.CaseName, test.Location).ShouldBe(("Casos", "Casos(a: 1)", null));
    }

    [Fact(DisplayName = "Deve ignorar nós de grupo")]
    [Trait("Category", "Success")]
    public void ToDiscovered_GroupNode_ShouldReturnNull()
    {
        // Act
        var test = MtpNodeMapper.ToDiscovered(Node("""{"uid":"g","display-name":"Grupo","node-type":"group"}"""), "/s/p.csproj");

        // Assert
        test.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve converter o resultado com duração, erro, stack trace e saída")]
    [Trait("Category", "Success")]
    public void ToResult_FailedNode_ShouldMapDetails()
    {
        // Arrange
        var node = Node("""
            {"uid":"u1","execution-state":"failed","time.duration-ms":8.5,"error.message":"esperado 6","error.stacktrace":"at X()",
             "standardOutput":"linha"}
            """);

        // Act
        var result = MtpNodeMapper.ToResult(node);

        // Assert
        result.ShouldBe(new TestCaseResult("u1", TestOutcome.Failed, TimeSpan.FromMilliseconds(8.5), "linha", "esperado 6", "at X()"));
    }

    [Theory(DisplayName = "Deve traduzir cada estado do protocolo")]
    [Trait("Category", "Success")]
    [InlineData("in-progress", TestOutcome.Running)]
    [InlineData("passed", TestOutcome.Passed)]
    [InlineData("skipped", TestOutcome.Skipped)]
    [InlineData("timed-out", TestOutcome.Failed)]
    [InlineData("error", TestOutcome.Failed)]
    [InlineData("canceled", TestOutcome.Cancelled)]
    public void ToResult_States_ShouldMapOutcome(string state, TestOutcome expected)
    {
        // Act
        var result = MtpNodeMapper.ToResult(Node($$"""{"uid":"u","execution-state":"{{state}}"}"""));

        // Assert
        result.ShouldNotBeNull().Outcome.ShouldBe(expected);
    }

    [Fact(DisplayName = "Não deve gerar resultado para um nó só descoberto")]
    [Trait("Category", "Success")]
    public void ToResult_DiscoveredNode_ShouldReturnNull()
    {
        // Act
        var result = MtpNodeMapper.ToResult(Node("""{"uid":"u","execution-state":"discovered"}"""));

        // Assert
        result.ShouldBeNull();
    }
}