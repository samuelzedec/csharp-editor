namespace Csharp.Editor.IntegrationTests.Testing;

/// <summary>
/// Os testes do runner compilam soluções inteiras e sobem test hosts: juntos na mesma coleção eles
/// rodam um depois do outro, sem empilhar vários builds ao mesmo tempo (o que deixa a suíte instável).
/// A <c>TestSolution</c> compilada é uma só para a coleção.
/// </summary>
[CollectionDefinition(Name)]
public sealed class TestRunnerCollection : ICollectionFixture<TestSolutionFixture>
{
    public const string Name = "Runner de testes";
}