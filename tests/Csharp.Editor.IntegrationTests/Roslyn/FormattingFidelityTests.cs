using System.Diagnostics;

using Csharp.Editor.Core.Editing;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Lsp.Language;

namespace Csharp.Editor.IntegrationTests.Roslyn;

/// <summary>Critério da Fase 1A (E5): formatar pela IDE dá o mesmo resultado do <c>dotnet format</c>.</summary>
[Collection(LanguageServerCollection.Name)]
public sealed class FormattingFidelityTests(LanguageServerFixture fixture)
{
    private static readonly string[] Relative = ["src", "Sample.Domain", "Formatting", "Unformatted.cs"];

    [Fact(DisplayName = "Deve formatar o arquivo mal formatado igual ao dotnet format")]
    [Trait("Category", "Success")]
    public async Task SampleSolution_Format_ShouldMatchDotnetFormat()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var server = SampleWorkspace.Copy("SampleSolution");
        using var reference = SampleWorkspace.Copy("SampleSolution");
        await using var sync = new DocumentSyncFeature();
        var language = new LanguageFeatures(sync);
        await using var host = fixture.CreateHost(sync, language);
        await host.OpenAsync(server.PathOf("SampleSolution.slnx"), cancellationToken);
        await LanguageServerFixture.WaitForStatusAsync(host, ServerStatus.Ready, cancellationToken);
        var file = server.PathOf(Relative);
        var original = await File.ReadAllTextAsync(file, cancellationToken);
        var uri = DocumentUri.FromFilePath(file);
        sync.Open(uri, "csharp", original);

        // Act
        var edits = await language.FormatAsync(uri, range: null, tabSize: 4, insertSpaces: true, cancellationToken);
        var output = await RunDotnetAsync(reference.Root, ["format", "whitespace", ".", "--folder", "--include", string.Join('/', Relative)], cancellationToken);
        var expected = await File.ReadAllTextAsync(reference.PathOf(Relative), cancellationToken);

        // Assert
        edits.IsSuccess.ShouldBeTrue(edits.IsFailure ? edits.Error.Message : null);
        edits.Value!.ShouldNotBeEmpty();
        expected.ShouldNotBe(original, output);
        TextEdits.Apply(new DocumentText(original), edits.Value!).Value.ShouldBe(expected);
    }

    private static async Task<string> RunDotnetAsync(string directory, string[] arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return await output + "\n" + await error;
    }
}