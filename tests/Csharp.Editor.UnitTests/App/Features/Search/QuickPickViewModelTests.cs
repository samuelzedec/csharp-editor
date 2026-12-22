using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Search;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Language;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Protocol.Roslyn;
using Csharp.Editor.UnitTests.App.Features.Shell;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.UnitTests.App.Features.Search;

public sealed class QuickPickViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"quickpick-{Guid.NewGuid():N}");
    private readonly CommandRegistry _commands = new();
    private readonly InMemorySearchHistoryStore _history = new();
    private readonly List<string> _executed = [];
    private readonly List<(string Path, TextPosition? Position)> _opened = [];
    private readonly List<(string Query, CancellationToken Token)> _symbolQueries = [];
    private SolutionTarget? _target;
    private string? _active;

    public QuickPickViewModelTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "src", "App"));
        Directory.CreateDirectory(Path.Combine(_root, "bin"));
        File.WriteAllText(Path.Combine(_root, "src", "App", "Program.cs"), "");
        File.WriteAllText(Path.Combine(_root, "src", "App", "MainWindowViewModel.cs"), "");
        File.WriteAllText(Path.Combine(_root, "bin", "Program.dll"), "");
        _target = new SolutionTarget(_root, null, []);
        _commands.Register(CommandIds.EditorSave, "Salvar", _ => Execute(CommandIds.EditorSave));
        _commands.Register(CommandIds.CodeFormatDocument, "Formatar documento", _ => Execute(CommandIds.CodeFormatDocument));
        _commands.Register(CommandIds.TestsRunAll, "Rodar todos os testes", _ => Execute(CommandIds.TestsRunAll), _ => false);
        _commands.Register(CommandIds.QuickPickNext, "Próximo resultado", _ => Task.CompletedTask);
    }

    private Task Execute(string id)
    {
        _executed.Add(id);
        return Task.CompletedTask;
    }

    private async Task<(KeymapProvider Keymaps, QuickPickViewModel Pick)> CreateAsync(Func<string, CancellationToken, Task<Result<IReadOnlyList<SymbolMatch>>>>? symbols = null)
    {
        var keymaps = new KeymapProvider(NullLogger<KeymapProvider>.Instance, Path.Combine(_root, "keymap.json"), null, TimeSpan.FromMilliseconds(50));
        await keymaps.ReloadAsync(TestContext.Current.CancellationToken);
        var sources = new QuickPickSources(
            () => _target,
            () => _active,
            symbols ?? ((_, _) => Task.FromResult(Result<IReadOnlyList<SymbolMatch>>.Success([]))),
            (path, position) =>
            {
                _opened.Add((path, position));
                return Task.CompletedTask;
            });
        return (keymaps, new QuickPickViewModel(_commands, keymaps, _history, new ShellHarness.InlineDispatcher(), sources) { SymbolDelay = TimeSpan.Zero });
    }

    [Fact(DisplayName = "Deve listar as ações com atalho e indisponibilidade, sem os comandos internos da busca")]
    [Trait("Category", "Success")]
    public async Task Palette_ShouldListActions()
    {
        // Arrange
        var (keymaps, pick) = await CreateAsync();
        using var _ = keymaps;

        // Act
        await pick.OpenAsync(QuickPickMode.Palette);

        // Assert
        pick.IsOpen.ShouldBeTrue();
        pick.Items.Select(item => item.Value).ShouldBe([CommandIds.CodeFormatDocument, CommandIds.TestsRunAll, CommandIds.EditorSave]);
        pick.Items.Single(item => item.Value == CommandIds.EditorSave).Hint.ShouldNotBeNullOrEmpty();
        pick.Items.Single(item => item.Value == CommandIds.TestsRunAll).IsEnabled.ShouldBeFalse();
        pick.SelectedItem!.Value.ShouldBe(CommandIds.CodeFormatDocument);
    }

    [Fact(DisplayName = "Deve executar a ação escolhida, pôr nos recentes do topo e não executar ação indisponível")]
    [Trait("Category", "Success")]
    public async Task Palette_Accept_ShouldExecuteAndRemember()
    {
        // Arrange
        var (keymaps, pick) = await CreateAsync();
        using var _ = keymaps;
        await pick.OpenAsync(QuickPickMode.Palette);

        // Act
        pick.Query = "salv";
        await pick.AcceptAsync();
        await pick.OpenAsync(QuickPickMode.Palette);
        var first = pick.Items[0].Value;
        await pick.AcceptAsync(pick.Items.Single(item => item.Value == CommandIds.TestsRunAll));

        // Assert
        _executed.ShouldBe([CommandIds.EditorSave]);
        first.ShouldBe(CommandIds.EditorSave);
        _history.Saved.Commands.ShouldBe([CommandIds.EditorSave]);
        pick.IsOpen.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve achar arquivos da solução sem as pastas ignoradas e abrir o escolhido")]
    [Trait("Category", "Success")]
    public async Task Files_ShouldSearchAndOpen()
    {
        // Arrange
        var (keymaps, pick) = await CreateAsync();
        using var _ = keymaps;
        await pick.OpenAsync(QuickPickMode.Everywhere, QuickPickTab.Files);

        // Act
        pick.Query = "program";
        var found = pick.Items.Select(item => item.Title).ToList();
        pick.Query = "mwvm";
        await pick.AcceptAsync();

        // Assert
        found.ShouldBe(["Program.cs"]);
        _opened.ShouldHaveSingleItem().Path.ShouldEndWith("MainWindowViewModel.cs");
        pick.IsOpen.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve cancelar a busca de símbolos anterior a cada tecla e abrir o símbolo na posição")]
    [Trait("Category", "Success")]
    public async Task Symbols_ShouldCancelPreviousAndOpenAtPosition()
    {
        // Arrange
        var file = Path.Combine(_root, "src", "App", "Program.cs");
        var location = new DefinitionLocation(DocumentUri.FromFilePath(file), new TextRange(new TextPosition(3, 4), new TextPosition(3, 9)));
        var (keymaps, pick) = await CreateAsync(async (query, token) =>
        {
            _symbolQueries.Add((query, token));
            await Task.Yield();
            return Result<IReadOnlyList<SymbolMatch>>.Success([new SymbolMatch("Program", "Class", "App", location)]);
        });
        using var _ = keymaps;
        await pick.OpenAsync(QuickPickMode.Everywhere, QuickPickTab.Symbols);

        // Act
        pick.Query = "pr";
        var firstSearch = pick.Searching;
        pick.Query = "prog";
        await pick.Searching;
        await firstSearch;
        await pick.AcceptAsync();

        // Assert
        _symbolQueries.Select(item => item.Query).ShouldBe(["pr", "prog"]);
        _symbolQueries[0].Token.IsCancellationRequested.ShouldBeTrue();
        _opened.ShouldHaveSingleItem().ShouldBe((file, new TextPosition(3, 4)));
    }

    [Fact(DisplayName = "Deve juntar arquivos, símbolos e ações na aba Tudo e trocar de aba")]
    [Trait("Category", "Success")]
    public async Task AllTab_ShouldMergeAndMoveTabs()
    {
        // Arrange
        var (keymaps, pick) = await CreateAsync();
        using var _ = keymaps;
        await pick.OpenAsync(QuickPickMode.Everywhere);

        // Act
        pick.Query = "s";
        await pick.Searching;
        var kinds = pick.Items.Select(item => item.Kind).Distinct().ToList();
        pick.MoveTab(-1);

        // Assert
        kinds.ShouldBe([QuickPickKind.File, QuickPickKind.Action]);
        pick.SelectedTab!.Tab.ShouldBe(QuickPickTab.Actions);
        pick.Items.ShouldAllBe(item => item.Kind == QuickPickKind.Action);
    }

    [Fact(DisplayName = "Deve listar os arquivos recentes da solução, com o atual por último e separados por solução")]
    [Trait("Category", "Success")]
    public async Task RecentFiles_ShouldBePerSolution()
    {
        // Arrange
        var (keymaps, pick) = await CreateAsync();
        using var _ = keymaps;
        var program = Path.Combine(_root, "src", "App", "Program.cs");
        var view = Path.Combine(_root, "src", "App", "MainWindowViewModel.cs");
        pick.RecordFile(program);
        pick.RecordFile(view);
        _active = view;
        var other = Path.Combine(_root, "src");
        _target = new SolutionTarget(other, null, []);
        pick.RecordFile(program);
        _target = new SolutionTarget(_root, null, []);

        // Act
        await pick.OpenAsync(QuickPickMode.RecentFiles);
        var recent = pick.Items.Select(item => item.Value).ToList();
        pick.Move(1);

        // Assert
        recent.ShouldBe([program, view]);
        pick.SelectedItem!.Value.ShouldBe(view);
        _history.Saved.Files.Count.ShouldBe(2);
        _history.Saved.FilesOf(Path.GetFullPath(other)).ShouldBe([program]);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}