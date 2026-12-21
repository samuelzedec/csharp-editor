using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.UnitTests.App.Features.Shell;

/// <summary>Do diagnostic do servidor até o sublinhado no explorer, na aba e as contagens (Fase 1A, E4).</summary>
public sealed class ErrorUnderlineFlowTests : IAsyncDisposable
{
    private readonly ShellHarness _shell = new();

    private static EditorDiagnostic At(string path, DiagnosticSeverity severity) =>
        new(DocumentUri.FromFilePath(path), new TextRange(new TextPosition(0, 0), new TextPosition(0, 1)), severity, "mensagem", "CS0103");

    [Fact(DisplayName = "Deve sublinhar solução e aba só depois do debounce e remover ao corrigir")]
    [Trait("Category", "Success")]
    public async Task ApplyDiagnostics_ErrorThenFixed_ShouldDebounceAndClear()
    {
        // Arrange
        var viewModel = _shell.CreateViewModel();
        viewModel.ErrorRefreshDelay = TimeSpan.FromMilliseconds(100);
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();
        var file = _shell.CreateFile("Program.cs");
        var tab = await viewModel.Editor.OpenAsync(file);
        var uri = DocumentUri.FromFilePath(file);
        var solutionNode = viewModel.Explorer.Nodes[0];

        // Act
        viewModel.ApplyDiagnostics(uri, [At(file, DiagnosticSeverity.Error)]);
        var beforeDebounce = solutionNode.HasErrors;
        var tabAfterError = tab!.HasErrors;
        await viewModel.ErrorRefresh;
        var afterDebounce = solutionNode.HasErrors;
        var counts = (viewModel.StatusBar.ErrorText, viewModel.StatusBar.WarningText, viewModel.Problems.Header);
        viewModel.ApplyDiagnostics(uri, []);
        await viewModel.ErrorRefresh;

        // Assert
        beforeDebounce.ShouldBeFalse();
        tabAfterError.ShouldBeTrue();
        afterDebounce.ShouldBeTrue();
        counts.ShouldBe(("1 erro", "0 avisos", "Problemas (1 erro, 0 avisos)"));
        solutionNode.HasErrors.ShouldBeFalse();
        tab.HasErrors.ShouldBeFalse();
    }

    [Fact(DisplayName = "Não deve sublinhar explorer nem aba quando o arquivo só tem avisos")]
    [Trait("Category", "Failed")]
    public async Task ApplyDiagnostics_WarningOnly_ShouldNotUnderline()
    {
        // Arrange
        var viewModel = _shell.CreateViewModel();
        viewModel.ErrorRefreshDelay = TimeSpan.Zero;
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();
        var file = _shell.CreateFile("Program.cs");
        var tab = await viewModel.Editor.OpenAsync(file);

        // Act
        viewModel.ApplyDiagnostics(DocumentUri.FromFilePath(file), [At(file, DiagnosticSeverity.Warning)]);
        await viewModel.ErrorRefresh;

        // Assert
        viewModel.Explorer.Nodes[0].HasErrors.ShouldBeFalse();
        tab!.HasErrors.ShouldBeFalse();
        viewModel.StatusBar.WarningText.ShouldBe("1 aviso");
    }

    public ValueTask DisposeAsync() => _shell.DisposeAsync();
}