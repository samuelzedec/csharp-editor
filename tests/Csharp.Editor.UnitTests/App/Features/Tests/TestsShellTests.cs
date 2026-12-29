using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Layout;
using Csharp.Editor.UnitTests.App.Features.Shell;

namespace Csharp.Editor.UnitTests.App.Features.Tests;

public sealed class TestsShellTests : IAsyncDisposable
{
    private readonly ShellHarness _shell = new();

    [Fact(DisplayName = "Deve abrir o painel Testes pelo comando, no lugar de Problemas, e descobrir os testes")]
    [Trait("Category", "Success")]
    public async Task ToggleTests_ShouldShowPanelAndLoad()
    {
        // Arrange
        _shell.TestSession.Discovered.Add(FakeTestSession.Test("CalcTests", "Add"));
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.ViewToggleTests);
        await viewModel.Tests.Operation;

        // Assert
        viewModel.ToolWindows.IsTestsVisible.ShouldBeTrue();
        viewModel.ToolWindows.IsProblemsVisible.ShouldBeFalse();
        viewModel.SideBarBottom.Single(item => item.CommandId == CommandIds.ViewToggleTests).IsActive.ShouldBeTrue();
        _shell.TestSession.Calls.ShouldBe([$"load:{Path.GetFullPath(_shell.Solution)}"]);
        viewModel.Tests.Rows.ShouldNotBeEmpty();
    }

    [Fact(DisplayName = "Deve abrir o painel ao executar todos os testes com ele fechado")]
    [Trait("Category", "Success")]
    public async Task RunAll_WithPanelClosed_ShouldShowPanel()
    {
        // Arrange
        _shell.TestSession.Discovered.Add(FakeTestSession.Test("CalcTests", "Add"));
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.TestsRunAll);
        await viewModel.Tests.Operation;

        // Assert
        viewModel.ToolWindows.IsTestsVisible.ShouldBeTrue();
        _shell.TestSession.Calls.ShouldContain("runAll");
        _shell.Commands.CanExecute(CommandIds.TestsRerunLast).ShouldBeTrue();
        _shell.Commands.CanExecute(CommandIds.TestsCancel).ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve depurar o teste do marcador pelo painel Depurar, sem virar a última execução")]
    [Trait("Category", "Success")]
    public async Task DebugMarker_ShouldDebugWithDebugPanel()
    {
        // Arrange
        _shell.TestSession.Discovered.Add(FakeTestSession.Test("CalcTests", "Add"));
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();
        var document = new AvaloniaEdit.Document.TextDocument("class CalcTests { void Add() {} }");
        var marker = new Csharp.Editor.App.Features.Tests.TestMarker(document.CreateAnchor(0), "/work/Sample.Tests/CalcTests.cs", "Sample.Tests", "CalcTests", "Add");

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.TestsDebugMarker, marker);
        await viewModel.Tests.Operation;

        // Assert
        _shell.TestSession.Calls.ShouldContain("debug");
        _shell.TestSession.Debugger.ShouldBeSameAs(viewModel.DebugPanel);
        _shell.Commands.CanExecute(CommandIds.TestsRerunLast).ShouldBeFalse();
    }

    [Fact(DisplayName = "Não deve permitir executar testes sem solução aberta")]
    [Trait("Category", "Failed")]
    public async Task RunAll_WithoutSolution_ShouldBeUnavailable()
    {
        // Arrange
        var viewModel = _shell.CreateViewModel();
        await viewModel.InitializeAsync();

        // Act
        var executed = await _shell.Commands.ExecuteAsync(CommandIds.TestsRunAll);

        // Assert
        executed.ShouldBeFalse();
        _shell.TestSession.Calls.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve esconder Testes ao abrir Problemas ou Terminal, sem salvar a visibilidade de Testes")]
    [Trait("Category", "Success")]
    public async Task Toggles_ShouldShareBottomPanel()
    {
        // Arrange
        var layout = new ToolWindowsViewModel(_shell.Layouts, TimeSpan.Zero);

        // Act
        layout.ToggleTests();
        var bottomWithTests = layout.IsBottomVisible;
        layout.ToggleTerminal();
        await layout.Saving;

        // Assert
        bottomWithTests.ShouldBeTrue();
        layout.IsTestsVisible.ShouldBeFalse();
        layout.IsTerminalVisible.ShouldBeTrue();
        layout.IsProblemsVisible.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve executar o teste do cursor: o método acima dele, ou a classe antes do primeiro método")]
    [Trait("Category", "Success")]
    public async Task RunAtCursor_ShouldRunMethodAboveCaret()
    {
        // O TextDocument tem afinidade de thread: o teste inteiro roda numa thread só, como a UI.
        using var ui = new Csharp.Editor.UnitTests.Fakers.SingleThreadDispatcher();
        await ui.RunAsync(async () =>
        {
            // Arrange
            _shell.TestSession.Discovered.AddRange([FakeTestSession.Test("CalcTests", "Add"), FakeTestSession.Test("CalcTests", "Sum")]);
            var viewModel = _shell.CreateViewModel();
            viewModel.InitialPath = _shell.Solution;
            await viewModel.InitializeAsync();
            var path = Path.Combine(_shell.Root, "CalcTests.cs");
            await File.WriteAllTextAsync(path, "namespace Sample.Tests;\nclass CalcTests\n{\n    void Add() { }\n    void Sum() { }\n}\n", TestContext.Current.CancellationToken);
            var tab = (await viewModel.Editor.OpenAsync(path)).ShouldNotBeNull();
            static Csharp.Editor.Core.Language.TestLens Lens(int line, int character, int length) =>
                new(new Csharp.Editor.Core.Text.TextRange(new(line, character), new(line, character + length)));
            var text = new AvaloniaEdit.Document.TextDocument("namespace Sample.Tests;\nclass CalcTests\n{\n    void Add() { }\n    void Sum() { }\n}\n");
            tab.TestMarkers = Csharp.Editor.App.Features.Tests.TestMarkerBuilder.Build(text, "/work/Sample.Tests/CalcTests.cs", [Lens(1, 6, 9), Lens(3, 9, 3), Lens(4, 9, 3)]);
            tab.Caret = new Csharp.Editor.Core.Text.TextPosition(4, 12);

            // Act
            var executed = await _shell.Commands.ExecuteAsync(CommandIds.TestsRunAtCursor);
            await viewModel.Tests.Operation;
            tab.Caret = new Csharp.Editor.Core.Text.TextPosition(0, 0);
            var atClass = viewModel.MarkerAtCursor();

            // Assert
            executed.ShouldBeTrue();
            viewModel.ToolWindows.IsTestsVisible.ShouldBeTrue();
            _shell.TestSession.RunRequests.ShouldHaveSingleItem().ShouldBe(["CalcTests.Sum"]);
            atClass.ShouldNotBeNull().IsClass.ShouldBeTrue();
        });
    }

    public ValueTask DisposeAsync() => _shell.DisposeAsync();
}