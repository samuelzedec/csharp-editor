using Csharp.Editor.Core.Language;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Protocol.Lsp.Diagnostics;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Lsp.Language;

namespace Csharp.Editor.IntegrationTests.Roslyn;

[Collection(LanguageServerCollection.Name)]
public sealed class LanguageFeaturesTests(LanguageServerFixture fixture)
{
    /// <remarks>
    /// O <see cref="DiagnosticsFeature"/> entra de propósito: o completion do Roslyn usa "frozen partial
    /// semantics", e sem nada forçando a compilação em segundo plano o acesso a membro (<c>x.</c>) volta vazio.
    /// Se o primeiro pedido chega antes dessa compilação, o servidor segue respondendo vazio enquanto o texto não
    /// muda; por isso cada tentativa apaga e digita o trecho de novo, em vez de só repetir o pedido.
    /// </remarks>
    [Fact(DisplayName = "Deve completar, mostrar hover e ir para definições em código da própria solução")]
    [Trait("Category", "Success")]
    public async Task SampleSolution_LanguageFeatures_ShouldWork()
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
        var lines = (await File.ReadAllTextAsync(file, cancellationToken)).Split('\n');
        sync.Open(uri, "csharp", string.Join('\n', lines));
        var addLine = Array.FindIndex(lines, line => line.Contains("_lines.Add(", StringComparison.Ordinal));
        var dot = lines[addLine].IndexOf("_lines.", StringComparison.Ordinal) + "_lines.".Length;
        var orderLine = lines[addLine].IndexOf("OrderLine(", StringComparison.Ordinal) + 2;
        var listLine = Array.FindIndex(lines, line => line.Contains("List<OrderLine>", StringComparison.Ordinal));
        var list = lines[listLine].IndexOf("List<", StringComparison.Ordinal) + 1;

        // Act: como no editor, o usuário acabou de digitar "_lines." numa linha nova
        var version = 1;
        var typedLine = new TextRange(new TextPosition(addLine, 0), new TextPosition(addLine + 1, 0));
        void Type() => sync.Change(uri, ++version, [new TextChange(new TextRange(typedLine.Start, typedLine.Start), "        _lines.\n")]);
        void Erase() => sync.Change(uri, ++version, [new TextChange(typedLine, string.Empty)]);
        Type();
        var completion = await RetryAsync(
            () => language.CompletionAsync(uri, new TextPosition(addLine, dot), '.', cancellationToken),
            result => result.IsSuccess && result.Value.Items.Any(item => item.Label == "Add"),
            beforeRetry: () =>
            {
                Erase();
                Type();
            },
            cancellationToken);
        completion.IsSuccess.ShouldBeTrue(completion.IsFailure ? completion.Error.Message : null);
        completion.Value!.Items.Select(item => item.Label).ShouldContain("Add", fixture.TraceTail());
        var resolved = await language.ResolveAsync(completion.Value!.Items.First(item => item.Label == "Add"), cancellationToken);
        Erase();
        var hover = await language.HoverAsync(uri, new TextPosition(addLine, orderLine), cancellationToken);
        var definition = await language.DefinitionAsync(uri, new TextPosition(addLine, orderLine), cancellationToken);
        var metadata = await language.DefinitionAsync(uri, new TextPosition(listLine, list), cancellationToken);

        // Assert
        resolved.IsSuccess.ShouldBeTrue(resolved.IsFailure ? resolved.Error.Message : null);
        (resolved.Value.Detail + resolved.Value.Documentation).ShouldContain("Add");
        hover.Value.ShouldNotBeNull().Text.ShouldContain("OrderLine");
        var target = definition.Value.ShouldHaveSingleItem();
        target.IsMetadata.ShouldBeFalse();
        Path.GetFileName(target.Uri.ToFilePath().Value).ShouldBe("OrderLine.cs");
        metadata.Value.ShouldNotBeEmpty();
        metadata.Value[0].IsMetadata.ShouldBeTrue(metadata.Value[0].Uri.Value);
    }

    private static async Task<T> RetryAsync<T>(Func<Task<T>> action, Func<T, bool> done, Action beforeRetry, CancellationToken cancellationToken)
    {
        var result = await action();
        for (var attempt = 0; attempt < 20 && !done(result); attempt++)
        {
            await Task.Delay(500, cancellationToken);
            beforeRetry();
            result = await action();
        }

        return result;
    }
}