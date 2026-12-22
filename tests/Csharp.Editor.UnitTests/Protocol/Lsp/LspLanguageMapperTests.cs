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
}