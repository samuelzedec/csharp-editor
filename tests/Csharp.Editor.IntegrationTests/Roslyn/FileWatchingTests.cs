using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.IntegrationTests.Fixtures;
using Csharp.Editor.Protocol.Lsp.Diagnostics;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Lsp.Files;

namespace Csharp.Editor.IntegrationTests.Roslyn;

/// <summary>Pendência da Fase 0 (E7): o watcher do cliente avisa o servidor sobre arquivos fechados.</summary>
[Collection(LanguageServerCollection.Name)]
public sealed class FileWatchingTests(LanguageServerFixture fixture)
{
    [Fact(DisplayName = "Deve atender os padrões do servidor e fazer um arquivo novo com erro aparecer nos diagnostics")]
    [Trait("Category", "Success")]
    public async Task SampleSolution_NewFileOnDisk_ShouldReachServer()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var workspace = SampleWorkspace.Copy("SampleSolution");
        await using var watching = new FileWatchingFeature();
        await using var sync = new DocumentSyncFeature();
        await using var diagnostics = new DiagnosticsFeature(sync);
        var file = workspace.PathOf("src", "Sample.Domain", "Quebrado.cs");
        var error = new TaskCompletionSource<EditorDiagnostic>(TaskCreationOptions.RunContinuationsAsynchronously);
        diagnostics.DiagnosticsChanged += (uri, items) =>
        {
            if (uri.ToFilePath() is { IsSuccess: true } path && Path.GetFileName(path.Value) == "Quebrado.cs"
                && items.FirstOrDefault(item => item.Severity == DiagnosticSeverity.Error) is { } found)
                error.TrySetResult(found);
        };
        await using var host = fixture.CreateHost(watching, sync, diagnostics);
        await host.OpenAsync(workspace.PathOf("SampleSolution.slnx"), cancellationToken);
        await LanguageServerFixture.WaitForStatusAsync(host, ServerStatus.Ready, cancellationToken);
        var watched = watching.WatchedDirectories;

        // Act
        await File.WriteAllTextAsync(file, "namespace Sample.Domain;\n\npublic sealed class Quebrado\n{\n    public int Valor => naoExiste;\n}\n", cancellationToken);
        var shown = await error.Task.WaitAsync(TimeSpan.FromSeconds(90), cancellationToken);

        // Assert
        watched.ShouldContain(directory => directory.EndsWith(Path.Combine("src", "Sample.Domain"), StringComparison.Ordinal));
        shown.Code.ShouldBe("CS0103", fixture.TraceTail());
        var trace = await ReadTraceAsync(cancellationToken);
        trace.Split('\n').ShouldContain(line => line.Contains("--> ", StringComparison.Ordinal)
            && line.Contains(FileWatchingFeature.Method, StringComparison.Ordinal) && line.Contains("Quebrado.cs", StringComparison.Ordinal));
    }

    private async Task<string> ReadTraceAsync(CancellationToken cancellationToken)
    {
        var path = Path.Combine(fixture.LogsDirectory, Csharp.Editor.Protocol.Tracing.FileProtocolTrace.FileName);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(cancellationToken);
    }
}