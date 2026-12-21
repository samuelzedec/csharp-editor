using System.Text.Json;

using Csharp.Editor.Core.Editing;
using Csharp.Editor.Core.Language;
using Csharp.Editor.Protocol.Lsp.Language;

namespace Csharp.Editor.UnitTests.Protocol.Lsp;

public sealed class CodeActionMapperTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact(DisplayName = "Deve converter ações do Roslyn sem edit, guardando o JSON para o resolve")]
    [Trait("Category", "Success")]
    public void ToEntries_RoslynActionWithoutEdit_ShouldKeepResolveHandle()
    {
        // Arrange
        var json = """
            [{"title":"using System.Text;","kind":"quickfix","data":{"UniqueIdentifier":"using System.Text;","NestedCodeActions":[]}}]
            """;

        // Act
        var entry = CodeActionMapper.ToEntries(Json(json)).ShouldHaveSingleItem();

        // Assert
        entry.Title.ShouldBe("using System.Text;");
        entry.Category.ShouldBe(CodeActionCategory.QuickFix);
        entry.Edit.ShouldBeNull();
        entry.ResolveHandle.ShouldBeOfType<JsonElement>().GetProperty("data").GetProperty("UniqueIdentifier").GetString().ShouldBe("using System.Text;");
    }

    [Fact(DisplayName = "Deve ordenar correções antes de refatorações, com a preferida no topo")]
    [Trait("Category", "Success")]
    public void ToEntries_MixedKinds_ShouldSortFixesFirst()
    {
        // Arrange
        var json = """
            [{"title":"Extrair método","kind":"refactor.extract"},
             {"title":"Gerar classe","kind":"quickfix"},
             {"title":"using System.Text;","kind":"quickfix","isPreferred":true},
             {"title":"Organizar usings","kind":"source.organizeImports"}]
            """;

        // Act
        var titles = CodeActionMapper.ToEntries(Json(json)).Select(entry => entry.Title);

        // Assert
        titles.ShouldBe(["using System.Text;", "Gerar classe", "Extrair método", "Organizar usings"]);
    }

    [Fact(DisplayName = "Deve transformar NestedCodeActions em grupo e já ler o edit quando vier pronto")]
    [Trait("Category", "Success")]
    public void ToEntries_NestedAndEdit_ShouldBuildGroupAndChange()
    {
        // Arrange
        var json = """
            [{"title":"Gerar tipo","kind":"quickfix","data":{"NestedCodeActions":[
               {"title":"Gerar classe em arquivo novo","kind":"quickfix","data":{}},
               {"title":"Gerar classe aninhada","kind":"quickfix","edit":{"changes":{"file:///tmp/a.cs":[{"range":{"start":{"line":0,"character":0},"end":{"line":0,"character":0}},"newText":"x"}]}}}]}}]
            """;

        // Act
        var group = CodeActionMapper.ToEntries(Json(json)).ShouldHaveSingleItem();

        // Assert
        group.IsGroup.ShouldBeTrue();
        group.Children!.Count.ShouldBe(2);
        group.Children[1].Edit!.Operations.ShouldHaveSingleItem().ShouldBeOfType<DocumentEdits>();
        group.Children[1].ResolveHandle.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve desabilitar corrigir tudo e ignorar comandos soltos do servidor")]
    [Trait("Category", "Failed")]
    public void ToEntries_FixAllAndBareCommand_ShouldDisableOrSkip()
    {
        // Arrange
        var json = """
            [{"title":"Corrigir todas as ocorrências","kind":"quickfix","command":{"title":"x","command":"roslyn.client.fixAllCodeAction"}},
             {"title":"Comando solto","command":"roslyn.algumComando"},
             {"title":"Desabilitada","kind":"refactor","disabled":{"reason":"Selecione uma expressão."}}]
            """;

        // Act
        var entries = CodeActionMapper.ToEntries(Json(json));

        // Assert
        entries.Count.ShouldBe(2);
        entries[0].DisabledReason.ShouldBe(CodeActionMapper.FixAllUnsupported);
        entries[1].DisabledReason.ShouldBe("Selecione uma expressão.");
        entries.ShouldAllBe(entry => !entry.IsEnabled);
    }
}