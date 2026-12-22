using Csharp.Editor.Core.Testing;
using Csharp.Editor.Testing.VSTest;

using static Csharp.Editor.UnitTests.Testing.FakeVSTestConsole;

namespace Csharp.Editor.UnitTests.Testing;

public sealed class VSTestCaseMapperTests
{
    private const string Project = "/s/Calc.Tests.csproj";

    [Fact(DisplayName = "Deve tirar o tipo da frente do nome do xUnit v2 e separar o caso da Theory")]
    [Trait("Category", "Success")]
    public void ToDiscovered_XunitV2Theory_ShouldUseManagedTypeAndStripPrefix()
    {
        // Arrange
        var testCase = Element("""
            {"Id":"x1","FullyQualifiedName":"Calc.T.CalculadoraTests.Casos","DisplayName":"Calc.T.CalculadoraTests.Casos(a: 1)",
             "CodeFilePath":"/s/CalculadoraTests.cs","LineNumber":20,
             "Properties":[{"Key":{"Id":"TestCase.ManagedType"},"Value":"Calc.T.CalculadoraTests"},
                           {"Key":{"Id":"TestCase.ManagedMethod"},"Value":"Casos(System.Int32)"},
                           {"Key":{"Id":"TestObject.Traits"},"Value":[{"Key":"Category","Value":"Success"}]}]}
            """);

        // Act
        var test = VSTestCaseMapper.ToDiscovered(testCase, Project).ShouldNotBeNull();

        // Assert
        (test.Namespace, test.ClassName, test.MethodName, test.DisplayName, test.CaseName).ShouldBe(("Calc.T", "CalculadoraTests", "Casos", "Casos(a: 1)", "Casos(a: 1)"));
        test.FullyQualifiedName.ShouldBe("Calc.T.CalculadoraTests.Casos");
        test.Location.ShouldBe(new TestLocation("/s/CalculadoraTests.cs", 20));
        test.Traits.ShouldBe([new TestTrait("Category", "Success")]);
    }

    [Fact(DisplayName = "Deve usar as propriedades do NUnit e reconhecer o caso pelos argumentos no nome")]
    [Trait("Category", "Success")]
    public void ToDiscovered_NUnitTestCase_ShouldUseNUnitProperties()
    {
        // Arrange
        var testCase = Element("""
            {"Id":"n1","FullyQualifiedName":"Calc.N.CalculadoraTests.Casos(1,1,2)","DisplayName":"Casos(1,1,2)",
             "Properties":[{"Key":{"Id":"NUnit.ClassName"},"Value":"Calc.N.CalculadoraTests"},{"Key":{"Id":"NUnit.MethodName"},"Value":"Casos"}]}
            """);

        // Act
        var test = VSTestCaseMapper.ToDiscovered(testCase, Project).ShouldNotBeNull();

        // Assert
        (test.Namespace, test.ClassName, test.MethodName, test.CaseName, test.Location).ShouldBe(("Calc.N", "CalculadoraTests", "Casos", "Casos(1,1,2)", null));
        test.FullyQualifiedName.ShouldBe("Calc.N.CalculadoraTests.Casos");
    }

    [Fact(DisplayName = "Deve reconhecer o caso do MSTest, que separa os argumentos com espaço")]
    [Trait("Category", "Success")]
    public void ToDiscovered_MSTestDataRow_ShouldSetCaseName()
    {
        // Arrange
        var testCase = Element("""
            {"Id":"m1","FullyQualifiedName":"Calc.M.CalculadoraTests.Casos","DisplayName":"Casos (1,1,2)",
             "Properties":[{"Key":{"Id":"TestCase.ManagedType"},"Value":"Calc.M.CalculadoraTests"},{"Key":{"Id":"TestCase.ManagedMethod"},"Value":"Casos"}]}
            """);

        // Act
        var test = VSTestCaseMapper.ToDiscovered(testCase, Project).ShouldNotBeNull();

        // Assert
        (test.MethodName, test.CaseName).ShouldBe(("Casos", "Casos (1,1,2)"));
    }

    [Fact(DisplayName = "Deve cair no nome completo quando o adaptador não manda tipo nem método")]
    [Trait("Category", "Success")]
    public void ToDiscovered_OnlyFullyQualifiedName_ShouldSplitIt()
    {
        // Act
        var test = VSTestCaseMapper.ToDiscovered(Element(TestCase("f1", "A.B.Classe.Metodo", "Metodo")), Project).ShouldNotBeNull();

        // Assert
        (test.Namespace, test.ClassName, test.MethodName, test.CaseName).ShouldBe(("A.B", "Classe", "Metodo", null));
    }

    [Theory(DisplayName = "Deve traduzir o resultado de cada desfecho do VSTest")]
    [Trait("Category", "Success")]
    [InlineData(0, TestOutcome.NotRun)]
    [InlineData(1, TestOutcome.Passed)]
    [InlineData(2, TestOutcome.Failed)]
    [InlineData(3, TestOutcome.Skipped)]
    [InlineData(4, TestOutcome.Failed)]
    public void ToResult_Outcomes_ShouldMap(int outcome, TestOutcome expected)
    {
        // Act
        var result = VSTestCaseMapper.ToResult(Element($$"""{"TestCase":{"Id":"t"},"Outcome":{{outcome}}}"""));

        // Assert
        result.ShouldNotBeNull().Outcome.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve levar duração, erro, stack trace e só a saída padrão e de erro do teste")]
    [Trait("Category", "Success")]
    public void ToResult_FailedWithMessages_ShouldMapDetails()
    {
        // Arrange
        var testResult = Element("""
            {"TestCase":{"Id":"t"},"Outcome":2,"ErrorMessage":"esperado 6","ErrorStackTrace":"at X()","Duration":"00:00:01.5000000",
             "Messages":[{"Category":"StdOutMsgs","Text":"linha 1\n"},{"Category":"AdditionalInfo","Text":"interno"},{"Category":"StdErrMsgs","Text":"erro"}]}
            """);

        // Act
        var result = VSTestCaseMapper.ToResult(testResult);

        // Assert
        result.ShouldBe(new TestCaseResult("t", TestOutcome.Failed, TimeSpan.FromSeconds(1.5), "linha 1\nerro", "esperado 6", "at X()"));
    }
}