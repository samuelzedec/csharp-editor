using System.Diagnostics;

using Csharp.Editor.Core.Editing;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Lsp.Language;

namespace Csharp.Editor.IntegrationTests.Roslyn;

/// <summary>Rename (Fase 1A, E6) contra o servidor real: edições em vários arquivos e a solução compila.</summary>
[Collection(LanguageServerCollection.Name)]
public sealed class RenameTests(LanguageServerFixture fixture)
{
    [Fact(DisplayName = "Deve renomear OrderLine em todos os arquivos e a solução deve compilar")]
    [Trait("Category", "Success")]
    public async Task SampleSolution_RenameType_ShouldEditAllFilesAndBuild()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var workspace = SampleWorkspace.Copy("SampleSolution");
        await using var sync = new DocumentSyncFeature();
        var language = new LanguageFeatures(sync);
        await using var host = fixture.CreateHost(sync, language);
        await host.OpenAsync(workspace.PathOf("SampleSolution.slnx"), cancellationToken);
        await LanguageServerFixture.WaitForStatusAsync(host, ServerStatus.Ready, cancellationToken);
        var file = workspace.PathOf("src", "Sample.Domain", "Orders", "Order.cs");
        var text = await File.ReadAllTextAsync(file, cancellationToken);
        var uri = DocumentUri.FromFilePath(file);
        sync.Open(uri, "csharp", text);
        var document = new DocumentText(text);
        var position = document.ToPosition(text.IndexOf("new OrderLine(", StringComparison.Ordinal) + "new Ord".Length);

        // Act
        var target = await language.PrepareRenameAsync(uri, position, document, cancellationToken);
        var change = await language.RenameAsync(uri, position, "PedidoItem", cancellationToken);
        var touched = await ApplyToDiskAsync(change.Value!, uri, text, cancellationToken);
        var build = await RunDotnetAsync(workspace.Root, ["build", "SampleSolution.slnx"], cancellationToken);

        // Assert
        target.IsSuccess.ShouldBeTrue(target.IsFailure ? target.Error.Message : null);
        target.Value!.Placeholder.ShouldBe("OrderLine");
        change.IsSuccess.ShouldBeTrue(change.IsFailure ? change.Error.Message : null);
        touched.Select(Path.GetFileName).ShouldContain("Order.cs");
        touched.Select(Path.GetFileName).ShouldContain("OrderLine.cs");
        (await File.ReadAllTextAsync(workspace.PathOf("src", "Sample.Domain", "Orders", "OrderLine.cs"), cancellationToken)).ShouldContain("PedidoItem");
        build.ExitCode.ShouldBe(0, build.Output);
    }

    /// <summary>Faz o papel do aplicador: o documento aberto parte do texto sincronizado; os demais, do disco.</summary>
    private static async Task<List<string>> ApplyToDiskAsync(WorkspaceChange change, DocumentUri openUri, string openText, CancellationToken cancellationToken)
    {
        List<string> touched = [];
        foreach (var edits in change.Operations.OfType<DocumentEdits>())
        {
            var path = edits.Uri.ToFilePath().Value!;
            var current = edits.Uri == openUri ? openText : await File.ReadAllTextAsync(path, cancellationToken);
            await File.WriteAllTextAsync(path, TextEdits.Apply(new DocumentText(current), edits.Edits).Value!, cancellationToken);
            touched.Add(path);
        }

        return touched;
    }

    private static async Task<(int ExitCode, string Output)> RunDotnetAsync(string directory, string[] arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return (process.ExitCode, await output + "\n" + await error);
    }
}