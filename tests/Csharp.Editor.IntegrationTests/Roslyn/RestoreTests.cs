using System.Diagnostics;

using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Protocol.Lsp.Diagnostics;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Lsp.Restore;

namespace Csharp.Editor.IntegrationTests.Roslyn;

/// <summary>
/// Pendência da Fase 0 (E7): com <c>project.assets.json</c> já existente o servidor não restaura ao
/// abrir e o <c>NU1010</c> não aparece; o restore manual o traz de volta.
/// </summary>
[Collection(LanguageServerCollection.Name)]
public sealed class RestoreTests(LanguageServerFixture fixture)
{
    [Fact(DisplayName = "Deve reexibir o NU1010 com o restore manual quando os assets já existem")]
    [Trait("Category", "Success")]
    public async Task BrokenSolution_ManualRestore_ShouldShowNuGetError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var workspace = SampleWorkspace.Copy("BrokenSolution");
        await RunDotnetAsync(workspace.Root, ["restore", "BrokenSolution.slnx"], cancellationToken);
        var restore = new RestoreFeature();
        await using var sync = new DocumentSyncFeature();
        await using var diagnostics = new DiagnosticsFeature(sync);
        var nuget = new TaskCompletionSource<EditorDiagnostic>(TaskCreationOptions.RunContinuationsAsynchronously);
        diagnostics.DiagnosticsChanged += (_, items) =>
        {
            if (items.FirstOrDefault(item => item.Code == "NU1010") is { } found)
                nuget.TrySetResult(found);
        };
        await using var host = fixture.CreateHost(restore, sync, diagnostics);
        await host.OpenAsync(workspace.PathOf("BrokenSolution.slnx"), cancellationToken);
        await LanguageServerFixture.WaitForStatusAsync(host, ServerStatus.Ready, cancellationToken);
        var shownOnOpen = nuget.Task.IsCompleted;

        // Act
        var result = await restore.RestoreAsync([], cancellationToken);
        var shown = await nuget.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);

        // Assert
        shownOnOpen.ShouldBeFalse();
        result.IsSuccess.ShouldBeTrue(result.IsFailure ? result.Error.Message : null);
        result.Value.ShouldBeFalse();
        shown.Severity.ShouldBe(DiagnosticSeverity.Error);
        Path.GetFileName(shown.Uri.ToFilePath().Value).ShouldBe("Broken.Packages.csproj");
    }

    private static async Task RunDotnetAsync(string directory, string[] arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        await output;
        await error;
    }
}