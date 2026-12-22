using Csharp.Editor.Core.Text;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Lsp.Language;

namespace Csharp.Editor.IntegrationTests.Roslyn;

[Collection(LanguageServerCollection.Name)]
public sealed class TestLensesTests(LanguageServerFixture fixture)
{
    [Theory(DisplayName = "Deve reconhecer pelo code lens a classe e os métodos de teste antes de qualquer build")]
    [Trait("Category", "Success")]
    [InlineData("XunitV3.Tests")]
    [InlineData("NUnit.Tests")]
    [InlineData("MSTest.Tests")]
    public async Task TestLensesAsync_ShouldFindClassAndTestMethods(string project)
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var workspace = SampleWorkspace.Copy("TestSolution");
        await using var sync = new DocumentSyncFeature();
        var language = new LanguageFeatures(sync);
        await using var host = fixture.CreateHost(sync, language);
        await host.OpenAsync(workspace.PathOf("TestSolution.slnx"), cancellationToken);
        await LanguageServerFixture.WaitForStatusAsync(host, ServerStatus.Ready, cancellationToken);
        var file = workspace.PathOf("tests", project, "CalculadoraTests.cs");
        var uri = DocumentUri.FromFilePath(file);
        var lines = (await File.ReadAllTextAsync(file, cancellationToken)).Split('\n');
        sync.Open(uri, "csharp", string.Join('\n', lines));

        // Act
        var result = await language.TestLensesAsync(uri, cancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue(result.IsFailure ? result.Error.Message : null);
        var names = result.Value!
            .Select(lens => lines[lens.Range.Start.Line][lens.Range.Start.Character..lens.Range.End.Character])
            .ToList();
        names.ShouldBe(
            ["CalculadoraTests", "Somar_DoisNumeros_Passa", "Multiplicar_DoisNumeros_Falha", "Ignorado", "Somar_Casos_Passa", "Saida_EscreveTexto_Passa", "Lento_DezSegundos_Passa"],
            ignoreOrder: true,
            fixture.TraceTail());
    }
}