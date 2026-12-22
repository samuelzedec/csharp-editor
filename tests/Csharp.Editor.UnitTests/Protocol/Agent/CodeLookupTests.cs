using System.Text.Json;

using Csharp.Editor.Core.Text;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.Protocol.Agent.Mcp.Code;
using Csharp.Editor.Protocol.Lsp.Diagnostics;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Lsp.Language;
using Csharp.Editor.Protocol.Roslyn;

using NSubstitute;

namespace Csharp.Editor.UnitTests.Protocol.Agent;

public sealed class CodeLookupTests
{
    private const string Source = "// Place\nclass Order\n{\n    void Place() => PlaceAll();\n    void PlaceAll() => Place();\n}\n";

    [Theory(DisplayName = "Deve achar o nome inteiro na linha pedida ou na mais próxima, aceitando nome qualificado")]
    [Trait("Category", "Success")]
    [InlineData("Place", 4, 3, 9)]
    [InlineData("Place", 6, 4, 23)]
    [InlineData("Place", null, 0, 3)]
    [InlineData("Order.PlaceAll()", 5, 4, 9)]
    public void Occurrences_Symbol_ShouldStartAtNearestLine(string symbol, int? line, int expectedLine, int expectedCharacter) =>
        // Act & Assert
        CodeLookup.Occurrences(new DocumentText(Source), symbol, line).First().ShouldBe(new TextPosition(expectedLine, expectedCharacter));

    [Theory(DisplayName = "Não deve achar pedaço de nome nem símbolo vazio")]
    [Trait("Category", "Failed")]
    [InlineData("Plac")]
    [InlineData("()")]
    public void Occurrences_NoWholeName_ShouldBeEmpty(string symbol) =>
        // Act & Assert
        CodeLookup.Occurrences(new DocumentText(Source), symbol, null).ShouldBeEmpty();

    [Fact(DisplayName = "Deve esperar a recarga dos projetos em vez de desistir na hora")]
    [Trait("Category", "Success")]
    public async Task WaitUntilReadyAsync_LoadingThenReady_ShouldWait()
    {
        // Arrange
        await using var sync = new DocumentSyncFeature();
        var host = Substitute.For<ILanguageServerHost>();
        host.Status.Returns(ServerStatus.LoadingProjects);
        var waiting = new CodeLookup(sync, host).WaitUntilReadyAsync(TestContext.Current.CancellationToken);
        var early = waiting.IsCompleted;

        // Act
        host.Status.Returns(ServerStatus.Ready);
        var reason = await waiting.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        // Assert
        early.ShouldBeFalse();
        reason.ShouldBeNull();
    }

    [Theory(DisplayName = "Deve explicar por que não responde enquanto a solução não está pronta")]
    [Trait("Category", "Failed")]
    [InlineData(ServerStatus.LoadingProjects, "carregando")]
    [InlineData(ServerStatus.Error, "não está rodando")]
    public async Task Tools_ServerNotReady_ShouldReturnReason(ServerStatus status, string expected)
    {
        // Arrange
        await using var sync = new DocumentSyncFeature();
        await using var diagnostics = new DiagnosticsFeature(sync);
        var host = Substitute.For<ILanguageServerHost>();
        host.Status.Returns(status);
        var lookup = new CodeLookup(sync, host) { LoadLimit = TimeSpan.FromMilliseconds(50) };
        using var arguments = JsonDocument.Parse("""{"file":"A.cs","symbol":"A","query":"A"}""");

        // Act
        var fromDiagnostics = await new DiagnosticsTool(diagnostics, lookup).CallAsync(arguments.RootElement, TestContext.Current.CancellationToken);
        var fromDefinition = await new DefinitionTool(new LanguageFeatures(sync), lookup).CallAsync(arguments.RootElement, TestContext.Current.CancellationToken);
        var fromSymbols = await new SymbolsTool(new LanguageFeatures(sync), lookup).CallAsync(arguments.RootElement, TestContext.Current.CancellationToken);

        // Assert
        fromDiagnostics.IsError.ShouldBeTrue();
        fromDiagnostics.Text.ShouldContain(expected);
        fromDefinition.ShouldBe(fromDiagnostics);
        fromSymbols.ShouldBe(fromDiagnostics);
    }
}