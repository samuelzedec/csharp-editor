using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Terminal.Emulation;
using Csharp.Editor.Terminal.Links;
using Csharp.Editor.UnitTests.App.Features.Shell;

namespace Csharp.Editor.UnitTests.App.Features.Terminal;

/// <summary>Mod+clique nos links da saída do terminal (Fase 1C, E5).</summary>
public sealed class TerminalLinksTests : IAsyncDisposable
{
    private readonly ShellHarness _shell = new();

    private static TerminalLink Link(TerminalLinkKind kind, string target, int? line = null, int? column = null) =>
        new(kind, target, line, column, new TerminalPosition(0, 0), new TerminalPosition(0, target.Length - 1));

    private async Task<Csharp.Editor.App.Features.Shell.MainWindowViewModel> OpenSolutionAsync()
    {
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();
        await _shell.Commands.ExecuteAsync(CommandIds.ViewToggleTerminal);
        return viewModel;
    }

    [Fact(DisplayName = "Deve abrir Program.cs(12,5) no editor na linha 12, coluna 5")]
    [Trait("Category", "Success")]
    public async Task OpenLink_CompilerError_ShouldOpenFileAtPosition()
    {
        // Arrange
        var path = _shell.CreateFile("Program.cs", string.Concat(Enumerable.Repeat("class Program { }\n", 20)));
        var viewModel = await OpenSolutionAsync();
        TextPosition? navigated = null;
        viewModel.Editor.NavigationRequested += navigation => navigated = navigation.Position;

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.TerminalOpenLink, Link(TerminalLinkKind.File, "Program.cs", 12, 5));

        // Assert
        viewModel.Editor.ActiveTab.ShouldNotBeNull().FilePath.ShouldBe(path);
        navigated.ShouldBe(new TextPosition(11, 4));
    }

    [Fact(DisplayName = "Não deve abrir nada quando o arquivo do link não existe")]
    [Trait("Category", "Failed")]
    public async Task OpenLink_MissingFile_ShouldDoNothing()
    {
        // Arrange
        var viewModel = await OpenSolutionAsync();

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.TerminalOpenLink, Link(TerminalLinkKind.File, "Missing.cs", 1, 1));

        // Assert
        viewModel.Editor.ActiveTab.ShouldBeNull();
    }

    [Theory(DisplayName = "Deve mandar só URLs http(s) para o navegador")]
    [Trait("Category", "Success")]
    [InlineData("https://learn.microsoft.com/dotnet", true)]
    [InlineData("http://localhost:5000", true)]
    [InlineData("file:///etc/passwd", false)]
    public async Task OpenLink_Url_ShouldOpenBrowserOnlyForHttp(string url, bool opened)
    {
        // Arrange
        await OpenSolutionAsync();

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.TerminalOpenLink, Link(TerminalLinkKind.Url, url));

        // Assert
        _shell.Urls.Opened.Count.ShouldBe(opened ? 1 : 0);
    }

    public async ValueTask DisposeAsync() => await _shell.DisposeAsync();
}