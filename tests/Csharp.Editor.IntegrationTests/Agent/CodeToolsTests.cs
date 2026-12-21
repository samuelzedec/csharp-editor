using System.Diagnostics;
using System.Text.Json;

using Csharp.Editor.Core.Text;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Protocol.Agent.Mcp;
using Csharp.Editor.Protocol.Agent.Mcp.Code;
using Csharp.Editor.Protocol.Lsp.Diagnostics;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Lsp.Files;
using Csharp.Editor.Protocol.Lsp.Language;

namespace Csharp.Editor.IntegrationTests.Agent;

/// <summary>Ferramentas que a IDE oferece ao Claude, contra o servidor real e com os arquivos fechados no editor.</summary>
[Collection(CodeToolsCollection.Name)]
public sealed class CodeToolsTests(LanguageServerFixture fixture)
{
    private CancellationToken Token => TestContext.Current.CancellationToken;

    private async Task<string> CallAsync(IMcpTool tool, string arguments)
    {
        var watch = Stopwatch.StartNew();
        using var document = JsonDocument.Parse(arguments);
        var result = await tool.CallAsync(document.RootElement, Token);
        TestContext.Current.TestOutputHelper?.WriteLine($"{tool.Name} {arguments} ({watch.ElapsedMilliseconds} ms)\n{result.Text}\n");
        result.IsError.ShouldBeFalse(result.Text);
        return result.Text.Replace('\\', '/');
    }

    [Fact(DisplayName = "Deve navegar por definição, tipo, usos, implementações e nome sem abrir os arquivos no editor")]
    [Trait("Category", "Success")]
    public async Task NavigationTools_ClosedFiles_ShouldAnswerFromRoslyn()
    {
        // Arrange
        using var workspace = SampleWorkspace.Copy("SampleSolution");
        await File.WriteAllTextAsync(workspace.PathOf("src", "Sample.Domain", "Shapes.cs"), "namespace Sample.Domain;\n\npublic interface IShape { double Area(); }\n\npublic sealed class Circle : IShape { public double Area() => 3; }\n", Token);
        await using var sync = new DocumentSyncFeature();
        await using var diagnostics = new DiagnosticsFeature(sync);
        var language = new LanguageFeatures(sync);
        await using var files = new FileWatchingFeature();
        await using var host = fixture.CreateHost(sync, diagnostics, language, files);
        await host.OpenAsync(workspace.PathOf("SampleSolution.slnx"), Token);
        await LanguageServerFixture.WaitForStatusAsync(host, ServerStatus.Ready, Token);
        var lookup = new CodeLookup(sync, host);

        // Act
        var definition = await CallAsync(new DefinitionTool(language, lookup), """{"file":"src/Sample.Domain/Orders/Order.cs","symbol":"OrderLine","line":24}""");
        var hover = await CallAsync(new HoverTool(language, lookup), """{"file":"src/Sample.Domain/Orders/Order.cs","symbol":"_lines.Sum"}""");
        var references = await CallAsync(new ReferencesTool(language, lookup), """{"file":"src/Sample.Domain/Orders/Order.cs","symbol":"AddLine()","line":18}""");
        var implementations = await CallAsync(new ImplementationsTool(language, lookup), """{"file":"src/Sample.Domain/Shapes.cs","symbol":"IShape"}""");
        var symbols = await CallAsync(new SymbolsTool(language, lookup), """{"query":"OrderRepo"}""");

        // Assert
        definition.ShouldContain("src/Sample.Domain/Orders/OrderLine.cs:3: public sealed record OrderLine");
        hover.ShouldContain("Sum");
        hover.ShouldContain("decimal");
        references.ShouldContain("src/Sample.Domain/Orders/Order.cs:18: public void AddLine(");
        references.ShouldContain("tests/Sample.Tests/OrderTests.cs:");
        implementations.ShouldContain("src/Sample.Domain/Shapes.cs:5: public sealed class Circle");
        symbols.ShouldContain("class OrderRepository");
        symbols.ShouldContain("src/Sample.Domain/Orders/OrderRepository.cs:3");
    }

    [Fact(DisplayName = "Deve listar os erros da solução e refletir a correção, com o arquivo fechado ou aberto")]
    [Trait("Category", "Success")]
    public async Task DiagnosticsTool_FixedFile_ShouldStopReportingError()
    {
        // Arrange
        using var workspace = SampleWorkspace.Copy("BrokenSolution");
        await using var sync = new DocumentSyncFeature();
        await using var diagnostics = new DiagnosticsFeature(sync);
        var language = new LanguageFeatures(sync);
        await using var files = new FileWatchingFeature();
        await using var host = fixture.CreateHost(sync, diagnostics, language, files);
        await host.OpenAsync(workspace.PathOf("BrokenSolution.slnx"), Token);
        await LanguageServerFixture.WaitForStatusAsync(host, ServerStatus.Ready, Token);
        var tool = new DiagnosticsTool(diagnostics, new CodeLookup(sync, host));
        var file = workspace.PathOf("src", "Broken.Core", "Greeter.cs");
        var broken = await File.ReadAllTextAsync(file, Token);
        const string OnlyGreeter = """{"file":"src/Broken.Core/Greeter.cs"}""";

        // Act
        var whole = await CallAsync(tool, """{"errorsOnly":true}""");
        await File.WriteAllTextAsync(file, broken.Replace("nmae", "name", StringComparison.Ordinal), Token);
        var fixedOnDisk = await CallAsync(tool, OnlyGreeter);
        sync.Open(DocumentUri.FromFilePath(file), "csharp", broken);
        var brokenInEditor = await CallAsync(tool, OnlyGreeter);
        var start = new TextPosition(6, broken.Split('\n')[6].IndexOf("nmae", StringComparison.Ordinal));
        sync.Change(DocumentUri.FromFilePath(file), 2, [new TextChange(new TextRange(start, new TextPosition(6, start.Character + 4)), "name")]);
        var fixedInEditor = await CallAsync(tool, OnlyGreeter);

        // Assert
        whole.ShouldContain("src/Broken.Core/Greeter.cs:7:");
        whole.ShouldContain("erro CS0103");
        fixedOnDisk.ShouldBe("Nenhum erro nem aviso em src/Broken.Core/Greeter.cs.");
        brokenInEditor.ShouldContain("erro CS0103");
        fixedInEditor.ShouldBe("Nenhum erro nem aviso em src/Broken.Core/Greeter.cs.");
    }
}

/// <summary>Coleção à parte para rodar em paralelo com a do servidor de linguagem; cada teste tem o próprio servidor.</summary>
[CollectionDefinition(Name)]
public sealed class CodeToolsCollection : ICollectionFixture<LanguageServerFixture>
{
    public const string Name = "ferramentas-do-claude";
}