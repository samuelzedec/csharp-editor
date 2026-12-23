using System.Text.Json;
using System.Text.Json.Nodes;

using Csharp.Editor.Core.Language;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Lsp.Language;

namespace Csharp.Editor.UnitTests.Protocol.Lsp;

public sealed class LspLanguageMapperTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact(DisplayName = "Deve ler a lista de completion e levar o data padrão para o resolve")]
    [Trait("Category", "Success")]
    public void ToCompletionList_WithItemDefaults_ShouldCarryDataForResolve()
    {
        // Arrange
        var result = Json("""
            {"isIncomplete":true,"itemDefaults":{"data":{"resultId":7}},"items":[
              {"label":"Add","kind":2,"sortText":"0001","textEditText":"Add"},
              {"label":"Count","kind":10,"insertText":"Count","data":{"own":1}}]}
            """);

        // Act
        var list = LspLanguageMapper.ToCompletionList(result);

        // Assert
        list.IsIncomplete.ShouldBeTrue();
        list.Items.Select(item => item.Kind).ShouldBe([CompletionKind.Method, CompletionKind.Property]);
        ((JsonObject)list.Items[0].ResolveHandle!)["data"]!["resultId"]!.GetValue<int>().ShouldBe(7);
        ((JsonObject)list.Items[1].ResolveHandle!)["data"]!["own"]!.GetValue<int>().ShouldBe(1);
        list.Items[0].EffectiveInsertText.ShouldBe("Add");
    }

    [Theory(DisplayName = "Deve ler o conteúdo do hover em qualquer formato do LSP")]
    [InlineData("""{"contents":{"kind":"markdown","value":"```csharp\nclass Order\n```"}}""", "class Order")]
    [InlineData("""{"contents":"texto simples"}""", "texto simples")]
    [InlineData("""{"contents":["a",{"language":"csharp","value":"b"}]}""", "a\n\nb")]
    [Trait("Category", "Success")]
    public void ToHover_Contents_ShouldBecomePlainText(string json, string expected)
    {
        // Act
        var hover = LspLanguageMapper.ToHover(Json(json));

        // Assert
        hover.ShouldNotBeNull().Text.ShouldBe(expected);
    }

    [Fact(DisplayName = "Não deve criar hover vazio")]
    [Trait("Category", "Failed")]
    public void ToHover_EmptyOrNull_ShouldBeNull()
    {
        // Act & Assert
        LspLanguageMapper.ToHover(Json("""{"contents":""}""")).ShouldBeNull();
        LspLanguageMapper.ToHover(Json("null")).ShouldBeNull();
    }

    [Fact(DisplayName = "Deve ler Location, Location[] e LocationLink[] e marcar metadata")]
    [Trait("Category", "Success")]
    public void ToDefinitions_AllShapes_ShouldMap()
    {
        // Arrange
        var file = DocumentUri.FromFilePath(Path.Combine(Path.GetTempPath(), "Order.cs"));
        var metadata = DocumentUri.FromFilePath(Path.Combine(Path.GetTempPath(), "MetadataAsSource", "abc", "List`1.cs"));
        var range = """{"start":{"line":4,"character":2},"end":{"line":4,"character":7}}""";

        // Act
        var single = LspLanguageMapper.ToDefinitions(Json($$"""{"uri":"{{file.Value}}","range":{{range}}}"""));
        var links = LspLanguageMapper.ToDefinitions(Json($$"""[{"targetUri":"{{metadata.Value}}","targetRange":{{range}},"targetSelectionRange":{{range}}}]"""));
        var none = LspLanguageMapper.ToDefinitions(Json("null"));

        // Assert
        var location = single.ShouldHaveSingleItem();
        location.Uri.ShouldBe(file);
        location.Range.Start.ShouldBe(new TextPosition(4, 2));
        location.IsMetadata.ShouldBeFalse();
        links.ShouldHaveSingleItem().IsMetadata.ShouldBeTrue();
        none.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve ler símbolos com tipo e container, e ignorar item sem posição")]
    [Trait("Category", "Success")]
    public void ToSymbols_MixedItems_ShouldMapLocatedOnes()
    {
        // Arrange
        var file = DocumentUri.FromFilePath(Path.Combine(Path.GetTempPath(), "Order.cs"));
        const string Located = """{"name":"Order","kind":5,"containerName":"Sample","location":{"uri":"URI","range":{"start":{"line":2,"character":0},"end":{"line":2,"character":5}}}}""";

        // Act
        var symbols = LspLanguageMapper.ToSymbols(Json($$"""[{{Located.Replace("URI", file.Value, StringComparison.Ordinal)}},{"name":"Solto","kind":6}]"""));

        // Assert
        var symbol = symbols.ShouldHaveSingleItem();
        (symbol.Name, symbol.Kind, symbol.Container).ShouldBe(("Order", "class", "Sample"));
        symbol.Location.Uri.ShouldBe(file);
        LspLanguageMapper.ToSymbols(Json("null")).ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve ler a edição do comando completionComplexEdit do resolve")]
    [Trait("Category", "Success")]
    public void ComplexEdit_RoslynCommand_ShouldReadEditAndCaret()
    {
        // Arrange
        var resolved = Json("""
            {"label":"summary","textEditText":"s","command":{"title":"CompleteComplexEditCommand","command":"roslyn.client.completionComplexEdit",
              "arguments":[{"uri":"file:///a.cs"},{"range":{"start":{"line":26,"character":9},"end":{"line":26,"character":10}},"newText":"summary"},false,894]}}
            """);

        // Act
        var edit = LspLanguageMapper.ComplexEdit(resolved);

        // Assert
        edit.ShouldBe(new TextEditAtCaret(new TextRange(new TextPosition(26, 9), new TextPosition(26, 10)), "summary", false, 894));
    }

    [Theory(DisplayName = "Não deve achar edição em resolve sem comando, com outro comando ou argumentos inválidos")]
    [InlineData("""{"label":"Add"}""")]
    [InlineData("""{"label":"Add","command":{"command":"outro.comando","arguments":[{},{"range":{"start":{"line":0,"character":0},"end":{"line":0,"character":1}},"newText":"x"}]}}""")]
    [InlineData("""{"label":"Add","command":{"command":"roslyn.client.completionComplexEdit","arguments":[{}]}}""")]
    [Trait("Category", "Failed")]
    public void ComplexEdit_WithoutValidCommand_ShouldReturnNull(string json)
    {
        // Act
        var edit = LspLanguageMapper.ComplexEdit(Json(json));

        // Assert
        edit.ShouldBeNull();
    }

    [Theory(DisplayName = "Deve ler a resposta do onAutoInsert como snippet ou texto simples")]
    [InlineData(2, true)]
    [InlineData(1, false)]
    [Trait("Category", "Success")]
    public void ToAutoInsert_ShouldReadEditAndFormat(int format, bool isSnippet)
    {
        // Arrange
        var result = Json($$$"""
            {"_vs_textEditFormat":{{{format}}},"_vs_textEdit":{"range":{"start":{"line":3,"character":7},"end":{"line":3,"character":7}},"newText":" <summary>\n    /// $0\n    /// </summary>"}}
            """);

        // Act
        var edit = LspLanguageMapper.ToAutoInsert(result);

        // Assert
        edit.ShouldNotBeNull().IsSnippet.ShouldBe(isSnippet);
        edit.Range.Start.ShouldBe(new TextPosition(3, 7));
        edit.NewText.ShouldStartWith(" <summary>");
    }

    [Fact(DisplayName = "Não deve inserir nada quando o onAutoInsert responde nulo")]
    [Trait("Category", "Failed")]
    public void ToAutoInsert_Null_ShouldReturnNull()
    {
        // Act
        var edit = LspLanguageMapper.ToAutoInsert(Json("null"));

        // Assert
        edit.ShouldBeNull();
    }
}