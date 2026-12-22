namespace Csharp.Editor.Core.Testing;

/// <summary>Plataforma pela qual o projeto de teste é descoberto e executado (ADR-0017).</summary>
public enum TestPlatform
{
    /// <summary>Microsoft.Testing.Platform, em modo servidor.</summary>
    TestingPlatform,

    /// <summary>VSTest, pelo <c>vstest.console</c> em modo de design.</summary>
    VSTest,
}

/// <summary>Estado de um teste no painel.</summary>
public enum TestOutcome
{
    NotRun,
    Running,
    Passed,
    Failed,
    Skipped,
    Cancelled,
}

/// <summary>Projeto de teste como o MSBuild o avaliou.</summary>
/// <param name="ProjectPath">Caminho absoluto do <c>.csproj</c>.</param>
/// <param name="TargetPath">Assembly ou executável de saída do build.</param>
public sealed record TestProject(string ProjectPath, string Name, string TargetPath, TestPlatform Platform);

/// <summary>Arquivo e linha (a partir de 1) onde o teste está declarado.</summary>
public sealed record TestLocation(string FilePath, int Line);

public sealed record TestTrait(string Name, string Value);

/// <summary>
/// Um teste como o runner o descobriu. Casos de <c>Theory</c>/<c>TestCase</c>/<c>DataRow</c> são
/// testes próprios, com <see cref="CaseName"/> preenchido e o mesmo método.
/// </summary>
/// <param name="Id">Identificador estável dado pelo runner, usado para executar.</param>
/// <param name="DisplayName">Nome a mostrar; respeita o <c>DisplayName</c> do framework.</param>
/// <param name="CaseName">Nome do caso parametrizado, ou <see langword="null"/> num teste simples.</param>
public sealed record DiscoveredTest(
    string Id,
    string ProjectPath,
    string FullyQualifiedName,
    string DisplayName,
    string Namespace,
    string ClassName,
    string MethodName,
    string? CaseName,
    TestLocation? Location,
    IReadOnlyList<TestTrait> Traits);

/// <summary>Resultado (ou mudança de estado) de um teste durante uma execução.</summary>
public sealed record TestCaseResult(
    string TestId,
    TestOutcome Outcome,
    TimeSpan? Duration = null,
    string? Output = null,
    string? ErrorMessage = null,
    string? StackTrace = null);