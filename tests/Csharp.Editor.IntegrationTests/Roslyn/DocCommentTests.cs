using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Language;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Protocol.Lsp.Diagnostics;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Lsp.Language;

namespace Csharp.Editor.IntegrationTests.Roslyn;

/// <summary>Comentários de documentação: tag pelo completion, modelo ao digitar <c>///</c> e continuação no Enter.</summary>
[Collection(LanguageServerCollection.Name)]
public sealed class DocCommentTests(LanguageServerFixture fixture)
{
    [Fact(DisplayName = "Deve completar a tag summary com a edição do resolve, modelar o /// e continuar o comentário no Enter")]
    [Trait("Category", "Success")]
    public async Task DocComments_ShouldCompleteTemplateAndContinue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var workspace = SampleWorkspace.Copy("SampleSolution");
        await using var sync = new DocumentSyncFeature();
        await using var diagnostics = new DiagnosticsFeature(sync);
        var language = new LanguageFeatures(sync);
        await using var host = fixture.CreateHost(sync, diagnostics, language);
        await host.OpenAsync(workspace.PathOf("SampleSolution.slnx"), cancellationToken);
        await LanguageServerFixture.WaitForStatusAsync(host, ServerStatus.Ready, cancellationToken);
        var file = workspace.PathOf("src", "Sample.Domain", "Orders", "Order.cs");
        var uri = DocumentUri.FromFilePath(file);
        var text = await File.ReadAllTextAsync(file, cancellationToken);
        var line = Array.FindIndex(text.Split('\n'), source => source.Contains("public void Place()", StringComparison.Ordinal));
        var version = 1;
        sync.Open(uri, "csharp", text);
        void Insert(int at, string inserted) => sync.Change(uri, ++version, [new TextChange(new TextRange(new TextPosition(at, 0), new TextPosition(at, 0)), inserted)]);
        void Remove(int from, int count) => sync.Change(uri, ++version, [new TextChange(new TextRange(new TextPosition(from, 0), new TextPosition(from + count, 0)), string.Empty)]);

        // Act: "/// <s" e a lista de completion
        Insert(line, "    /// <s\n");
        var summary = await RetryAsync(
            async () => (await language.CompletionAsync(uri, new TextPosition(line, 10), null, cancellationToken)) is { IsSuccess: true } list
                ? list.Value!.Items.FirstOrDefault(item => item.Label == "summary")
                : null,
            cancellationToken);
        var resolved = await language.ResolveAsync(summary.ShouldNotBeNull(fixture.TraceTail()), cancellationToken);
        Remove(line, 1);

        // Act: "///" sozinho acima do método
        Insert(line, "    ///\n");
        var template = await RetryAsync(
            async () => (await language.AutoInsertAsync(uri, new TextPosition(line, 7), '/', true, 4, cancellationToken)).Value,
            cancellationToken);
        Remove(line, 1);

        // Act: Enter dentro de um summary
        Insert(line, "    /// <summary>\n    /// Fecha o pedido.\n    \n    /// </summary>\n");
        var continuation = await language.AutoInsertAsync(uri, new TextPosition(line + 2, 4), '\n', true, 4, cancellationToken);

        // Assert
        summary.InsertText.ShouldBe("s");
        var edit = resolved.ShouldBeOfType<Result<CompletionEntry>>().Value.ShouldNotBeNull().Edit.ShouldNotBeNull(fixture.TraceTail());
        edit.NewText.ShouldBe("summary");
        edit.Range.Start.ShouldBe(new TextPosition(line, 9));
        edit.CaretOffset.ShouldNotBeNull();
        var (expanded, _) = template.ShouldNotBeNull(fixture.TraceTail()).Expand();
        expanded.ShouldContain("<summary>");
        expanded.ShouldContain("</summary>");
        continuation.IsSuccess.ShouldBeTrue(continuation.IsFailure ? continuation.Error.Message : null);
        continuation.Value.ShouldNotBeNull(fixture.TraceTail()).Expand().Text.ShouldContain("///");
    }

    private static async Task<T?> RetryAsync<T>(Func<Task<T?>> action, CancellationToken cancellationToken)
        where T : class
    {
        var result = await action();
        for (var attempt = 0; attempt < 20 && result is null; attempt++)
        {
            await Task.Delay(500, cancellationToken);
            result = await action();
        }

        return result;
    }
}