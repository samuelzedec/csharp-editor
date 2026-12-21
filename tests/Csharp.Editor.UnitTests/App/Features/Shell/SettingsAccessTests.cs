using Csharp.Editor.App.Features.Settings;

namespace Csharp.Editor.UnitTests.App.Features.Shell;

/// <summary>Configurações acessíveis e indentação transparente (Fase 1A, E1).</summary>
public sealed class SettingsAccessTests : IAsyncDisposable
{
    private readonly ShellHarness _shell = new();

    [Fact(DisplayName = "Deve abrir o painel na seção Editor ao clicar na indentação da status bar")]
    [Trait("Category", "Success")]
    public async Task StatusBarIndentation_Click_ShouldOpenEditorSection()
    {
        // Arrange
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();
        var sections = new List<SettingsSection>();

        // Act
        viewModel.StatusBar.OpenIndentationSettings!.Execute(null);
        var panel = _shell.Dialogs.SettingsShown!;
        panel.SectionRequested += sections.Add;
        viewModel.StatusBar.OpenIndentationSettings.Execute(null);

        // Assert
        panel.PendingSection.ShouldBe(SettingsSection.Editor);
        sections.ShouldBe([SettingsSection.Editor]);
        panel.RootDirectory.ShouldBe(_shell.Root);
    }

    [Fact(DisplayName = "Deve abrir as configurações pela tela inicial na seção Geral")]
    [Trait("Category", "Success")]
    public async Task WelcomeSettings_Click_ShouldOpenGeneralSection()
    {
        // Arrange
        var viewModel = _shell.CreateViewModel();
        await viewModel.InitializeAsync();

        // Act
        viewModel.Welcome.OpenSettings!.Execute(null);

        // Assert
        _shell.Dialogs.SettingsShown.ShouldNotBeNull();
        _shell.Dialogs.SettingsShown.PendingSection.ShouldBe(SettingsSection.General);
    }

    public ValueTask DisposeAsync() => _shell.DisposeAsync();
}