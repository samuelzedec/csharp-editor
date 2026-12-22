using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.UnitTests.App.Features.Shell;

namespace Csharp.Editor.UnitTests.App.Features.Commands;

public sealed class KeymapShellTests : IAsyncDisposable
{
    private readonly ShellHarness _shell = new();

    [Fact(DisplayName = "Deve abrir o keymap do usuário e, ao salvar, atualizar as dicas e avisar os atalhos ignorados")]
    [Trait("Category", "Success")]
    public async Task OpenUserFileAndSave_ShouldApplyKeymapAndReportProblems()
    {
        // Arrange
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Act
        var opened = await _shell.Commands.ExecuteAsync(CommandIds.KeymapOpenUserFile);
        var tab = viewModel.Editor.Tabs.ShouldHaveSingleItem();
        viewModel.KeymapChanged += () => changed.TrySetResult();
        await File.WriteAllTextAsync(
            tab.FilePath,
            """{ "remove": [ { "command": "view.toggleTests" } ], "add": [ { "key": "Mod+9", "command": "nao.existe" } ] }""",
            TestContext.Current.CancellationToken);
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        // Assert
        opened.ShouldBeTrue();
        Path.GetFileName(tab.FilePath).ShouldBe(KeymapProvider.UserFileName);
        viewModel.SideBarBottom.Single(item => item.CommandId == CommandIds.ViewToggleTests).ToolTip.ShouldBe("Testes");
        viewModel.Editor.Notice.ShouldNotBeNull().ShouldStartWith("Keymap: 1 aviso(s).");
        viewModel.Editor.Notice.ShouldContain("nao.existe");
    }

    [Theory(DisplayName = "Deve importar o keymap pelo comando só quando o relatório é confirmado")]
    [Trait("Category", "Success")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ImportCommand_ShouldApplyOnlyWhenConfirmed(bool apply)
    {
        // Arrange
        var viewModel = _shell.CreateViewModel();
        await viewModel.InitializeAsync();
        _shell.Dialogs.KeymapSource = Path.Combine(AppContext.BaseDirectory, "App", "Features", "Commands", "Import", "Fixtures", "visualstudio.vssettings");
        _shell.Dialogs.ApplyKeymapImport = apply;

        // Act
        var executed = await _shell.Commands.ExecuteAsync(CommandIds.KeymapImport);

        // Assert
        executed.ShouldBeTrue();
        _shell.Dialogs.KeymapPreview.ShouldNotBeNull().Original.Preset.ShouldBe("visualstudio");
        File.Exists(_shell.Keymaps.UserFilePath).ShouldBe(apply);
        _shell.Keymaps.PresetName.ShouldBe(apply ? "visualstudio" : KeymapProvider.DefaultPreset);
        if (apply)
            viewModel.Editor.Notice.ShouldNotBeNull().ShouldStartWith("Keymap importado de Visual Studio (visualstudio.vssettings)");
    }

    public ValueTask DisposeAsync() => _shell.DisposeAsync();
}