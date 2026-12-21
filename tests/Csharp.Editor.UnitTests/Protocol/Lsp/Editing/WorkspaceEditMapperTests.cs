using System.Text.Json;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Editing;
using Csharp.Editor.Protocol.Lsp.Editing;

namespace Csharp.Editor.UnitTests.Protocol.Lsp.Editing;

public sealed class WorkspaceEditMapperTests
{
    private const string Edit = """{"range":{"start":{"line":0,"character":0},"end":{"line":0,"character":3}},"newText":"int"}""";

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact(DisplayName = "Deve converter o mapa changes em edições sem versão")]
    [Trait("Category", "Success")]
    public void ToChange_Changes_ShouldMapEditsPerFile()
    {
        // Act
        var result = WorkspaceEditMapper.ToChange(Json($$$$"""{"changes":{"file:///tmp/a.cs":[{{{{Edit}}}}]}}"""));

        // Assert
        var edits = result.Value!.Operations.ShouldHaveSingleItem().ShouldBeOfType<DocumentEdits>();
        edits.ExpectedVersion.ShouldBeNull();
        edits.Uri.Value.ShouldBe("file:///tmp/a.cs");
        edits.Edits.ShouldHaveSingleItem().Text.ShouldBe("int");
    }

    [Fact(DisplayName = "Deve converter documentChanges com edições e operações de arquivo na ordem")]
    [Trait("Category", "Success")]
    public void ToChange_DocumentChanges_ShouldKeepOrderAndKinds()
    {
        // Arrange
        var json = $$$$"""
            {"changes":{"file:///tmp/ignorado.cs":[]},
             "documentChanges":[
               {"kind":"create","uri":"file:///tmp/b.cs","options":{"ignoreIfExists":true}},
               {"textDocument":{"uri":"file:///tmp/a.cs","version":7},"edits":[{{{{Edit}}}}]},
               {"kind":"rename","oldUri":"file:///tmp/a.cs","newUri":"file:///tmp/c.cs"},
               {"kind":"delete","uri":"file:///tmp/d.cs"}]}
            """;

        // Act
        var operations = WorkspaceEditMapper.ToChange(Json(json)).Value!.Operations;

        // Assert
        operations.Count.ShouldBe(4);
        operations[0].ShouldBeOfType<CreateFileOperation>().IgnoreIfExists.ShouldBeTrue();
        operations[1].ShouldBeOfType<DocumentEdits>().ExpectedVersion.ShouldBe(7);
        operations[2].ShouldBeOfType<RenameFileOperation>().NewUri.Value.ShouldBe("file:///tmp/c.cs");
        operations[3].ShouldBeOfType<DeleteFileOperation>();
    }

    [Fact(DisplayName = "Deve recusar operação de arquivo desconhecida")]
    [Trait("Category", "Failed")]
    public void ToChange_UnknownKind_ShouldFail()
    {
        // Act
        var result = WorkspaceEditMapper.ToChange(Json("""{"documentChanges":[{"kind":"copy","uri":"file:///tmp/a.cs"}]}"""));

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(WorkspaceEditMapper.InvalidEditCode);
    }

    [Fact(DisplayName = "Deve responder falha ao applyEdit quando não há quem aplique")]
    [Trait("Category", "Failed")]
    public async Task ApplyAsync_WithoutHandler_ShouldFail()
    {
        // Arrange
        var feature = new WorkspaceEditFeature();

        // Act
        var result = await feature.ApplyAsync(Json($$$$"""{"edit":{"changes":{"file:///tmp/a.cs":[{{{{Edit}}}}]}}}"""), TestContext.Current.CancellationToken);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Type.ShouldBe(ErrorType.Unavailable);
    }

    [Fact(DisplayName = "Deve entregar a edição convertida ao handler do applyEdit")]
    [Trait("Category", "Success")]
    public async Task ApplyAsync_WithHandler_ShouldPassChange()
    {
        // Arrange
        WorkspaceChange? received = null;
        var feature = new WorkspaceEditFeature
        {
            Handler = (change, _) =>
            {
                received = change;
                return Task.FromResult(Result.Success());
            },
        };

        // Act
        var result = await feature.ApplyAsync(Json($$$$"""{"label":"Renomear","edit":{"changes":{"file:///tmp/a.cs":[{{{{Edit}}}}]}}}"""), TestContext.Current.CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        received!.Operations.ShouldHaveSingleItem().ShouldBeOfType<DocumentEdits>();
    }
}