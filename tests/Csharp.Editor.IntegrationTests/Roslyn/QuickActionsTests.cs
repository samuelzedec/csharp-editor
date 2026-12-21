using System.Diagnostics;

using Csharp.Editor.Core.Editing;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Lsp.Language;

namespace Csharp.Editor.IntegrationTests.Roslyn;

/// <summary>Critério da Fase 1A (E6): <c>Alt+Enter</c> sobre um <c>using</c> faltando oferece e aplica a correção.</summary>
[Collection(LanguageServerCollection.Name)]
public sealed class QuickActionsTests(LanguageServerFixture fixture)
{
    [Fact(DisplayName = "Deve oferecer e aplicar o using faltando, e o projeto deve compilar")]
    [Trait("Category", "Success")]
    public async Task SampleSolution_MissingUsing_ShouldOfferAndApplyFix()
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
        var lines = (await File.ReadAllTextAsync(file, cancellationToken)).Split('\n').ToList();
        var line = lines.FindIndex(text => text.Contains("_lines.Add(", StringComparison.Ordinal));
        lines.Insert(line, "        var log = new StringBuilder().Append(product).ToString();");
        var text = string.Join('\n', lines);
        var uri = DocumentUri.FromFilePath(file);
        sync.Open(uri, "csharp", text);
        var caret = new TextPosition(line, lines[line].IndexOf("StringBuilder", StringComparison.Ordinal) + 3);

        // Act
        var actions = await RetryAsync(() => language.CodeActionsAsync(uri, new TextRange(caret, caret), [], cancellationToken), cancellationToken);
        var fix = actions.FirstOrDefault(action => action.Title == "using System.Text;");
        var change = fix is null ? null : await language.ResolveCodeActionAsync(fix, cancellationToken);
        var fixedText = change is { IsSuccess: true }
            ? change.Value!.Operations.OfType<DocumentEdits>().Where(edits => edits.Uri == uri)
                .Aggregate(text, (current, edits) => TextEdits.Apply(new DocumentText(current), edits.Edits).Value!)
            : text;
        await File.WriteAllTextAsync(file, fixedText, cancellationToken);
        var build = await RunDotnetAsync(workspace.Root, ["build", workspace.PathOf("src", "Sample.Domain", "Sample.Domain.csproj")], cancellationToken);

        // Assert
        fix.ShouldNotBeNull(string.Join(", ", actions.Select(action => action.Title)));
        fix.Category.ShouldBe(Csharp.Editor.Core.Language.CodeActionCategory.QuickFix);
        change!.IsSuccess.ShouldBeTrue(change.IsFailure ? change.Error.Message : null);
        fixedText.ShouldContain("using System.Text;");
        build.ExitCode.ShouldBe(0, build.Output);
    }

    /// <summary>Logo depois de abrir, o servidor pode ainda não ter compilação para sugerir correções.</summary>
    private static async Task<IReadOnlyList<Csharp.Editor.Core.Language.CodeActionEntry>> RetryAsync(
        Func<Task<Csharp.Editor.Core.Common.Result<IReadOnlyList<Csharp.Editor.Core.Language.CodeActionEntry>>>> request,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Csharp.Editor.Core.Language.CodeActionEntry> actions = [];
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var result = await request();
            actions = result.IsSuccess ? result.Value! : [];
            if (actions.Any(action => action.Category == Csharp.Editor.Core.Language.CodeActionCategory.QuickFix))
                return actions;

            await Task.Delay(500, cancellationToken);
        }

        return actions;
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