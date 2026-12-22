using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.App.Features.Tests;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Language;
using Csharp.Editor.Core.Testing;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Roslyn;
using Csharp.Editor.UnitTests.App.Features.Shell;
using Csharp.Editor.UnitTests.Fakers;

namespace Csharp.Editor.UnitTests.App.Features.Tests;

public sealed class TestMarkersServiceTests : IAsyncDisposable
{
    private const string Source = "namespace Sample.Tests;\n\npublic sealed class CalcTests\n{\n    public void Add() { }\n}\n";

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"markers-{Guid.NewGuid():N}");
    private readonly DocumentSyncFeature _sync = new();
    private readonly SingleThreadDispatcher _ui = new();
    private readonly FakeTestSession _session = new();
    private readonly List<DocumentUri> _requests = [];
    private IReadOnlyList<TestLens> _lenses = [Lens(2, 20, 9), Lens(4, 16, 3)];

    public TestMarkersServiceTests() => Directory.CreateDirectory(_root);

    private static TestLens Lens(int line, int character, int length) =>
        new(new TextRange(new TextPosition(line, character), new TextPosition(line, character + length)));

    private Task<Result<IReadOnlyList<TestLens>>> RequestAsync(DocumentUri uri, CancellationToken cancellationToken)
    {
        _requests.Add(uri);
        return Task.FromResult(Result<IReadOnlyList<TestLens>>.Success(_lenses));
    }

    private async Task<(EditorWorkspaceViewModel Editor, TestsPanelViewModel Tests, TestMarkersService Service, EditorDocumentViewModel Tab)> OpenAsync(string name = "CalcTests.cs")
    {
        var path = Path.Combine(_root, name);
        await File.WriteAllTextAsync(path, Source, TestContext.Current.CancellationToken);
        var editor = new EditorWorkspaceViewModel(_sync);
        var tests = new TestsPanelViewModel(_session, _ui);
        tests.SetTarget(new SolutionTarget(_root, Path.Combine(_root, "Sample.slnx"), []));
        var service = new TestMarkersService(editor, RequestAsync, tests, _ui, TimeSpan.Zero);
        var tab = (await editor.OpenAsync(path)).ShouldNotBeNull();
        await service.Pending;
        return (editor, tests, service, tab);
    }

    [Fact(DisplayName = "Deve marcar classe e métodos de teste ao abrir um arquivo C#")]
    [Trait("Category", "Success")]
    public async Task Open_CSharpTab_ShouldCreateMarkers()
    {
        await _ui.RunAsync(async () =>
        {
            // Act
            var (_, _, _, tab) = await OpenAsync();

            // Assert
            tab.TestMarkers.Select(marker => (marker.Line, marker.MethodName)).ShouldBe([(3, null), (5, "Add")]);
            tab.TestMarkers.ShouldAllBe(marker => marker.Outcome == TestOutcome.NotRun);
        });
    }

    [Fact(DisplayName = "Não deve pedir lentes para arquivo que não é C#")]
    [Trait("Category", "Failed")]
    public async Task Open_NonCSharpTab_ShouldNotRequest()
    {
        await _ui.RunAsync(async () =>
        {
            // Act
            var (_, _, _, tab) = await OpenAsync("notas.md");

            // Assert
            _requests.ShouldBeEmpty();
            tab.TestMarkers.ShouldBeEmpty();
        });
    }

    [Fact(DisplayName = "Deve pedir de novo depois de editar e mostrar o resultado da execução nos marcadores")]
    [Trait("Category", "Success")]
    public async Task EditAndRun_ShouldRefreshMarkersAndOutcomes()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var (_, tests, service, tab) = await OpenAsync();
            _session.Discovered.Add(FakeTestSession.Test("CalcTests", "Add") with { Location = new TestLocation(tab.FilePath, 5) });
            _lenses = [Lens(3, 20, 9), Lens(5, 16, 3)];

            // Act
            tab.Document.Insert(0, "// cabeçalho\n");
            await service.Pending;
            await tests.RunAllAsync();
            await tests.Operation;

            // Assert
            _requests.Count.ShouldBe(2);
            tab.TestMarkers.Select(marker => marker.Line).ShouldBe([4, 6]);
            tab.TestMarkers.Select(marker => marker.Outcome).ShouldBe([TestOutcome.Passed, TestOutcome.Passed]);
        });
    }

    [Fact(DisplayName = "Deve descartar a resposta de uma versão que já ficou velha")]
    [Trait("Category", "Failed")]
    public async Task Response_ForStaleVersion_ShouldBeDiscarded()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var path = Path.Combine(_root, "CalcTests.cs");
            await File.WriteAllTextAsync(path, Source, TestContext.Current.CancellationToken);
            var editor = new EditorWorkspaceViewModel(_sync);
            var tests = new TestsPanelViewModel(_session, _ui);
            var gate = new TaskCompletionSource<Result<IReadOnlyList<TestLens>>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var service = new TestMarkersService(editor, (_, _) => gate.Task, tests, _ui, TimeSpan.FromMinutes(1));
            var tab = (await editor.OpenAsync(path)).ShouldNotBeNull();
            var first = service.Pending;

            // Act
            tab.Document.Insert(0, "\n");
            gate.SetResult(Result<IReadOnlyList<TestLens>>.Success(_lenses));
            await first;

            // Assert
            tab.TestMarkers.ShouldBeEmpty();
        });
    }

    public async ValueTask DisposeAsync()
    {
        await _sync.DisposeAsync();
        _ui.Dispose();
        Directory.Delete(_root, recursive: true);
    }
}