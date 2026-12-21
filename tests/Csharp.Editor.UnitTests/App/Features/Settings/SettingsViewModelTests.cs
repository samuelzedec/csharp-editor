using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.App.Features.Settings;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Persistence;
using Csharp.Editor.Protocol.Lsp.Documents;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.UnitTests.App.Features.Settings;

public sealed class SettingsViewModelTests : IAsyncDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"settings-vm-{Guid.NewGuid():N}");
    private readonly DocumentSyncFeature _sync = new();
    private readonly SettingsService _service;

    public SettingsViewModelTests()
    {
        Directory.CreateDirectory(_directory);
        _service = new SettingsService(new JsonFileStore(NullLogger<JsonFileStore>.Instance), new AppPaths { UserDataDirectory = Path.Combine(_directory, "data") });
    }

    [Fact(DisplayName = "Deve persistir a configuração Ao iniciar entre execuções")]
    [Trait("Category", "Success")]
    public async Task ChangeOnStartup_ShouldPersistAcrossRuns()
    {
        // Arrange
        var viewModel = new SettingsViewModel(_service);
        var nextRun = new SettingsService(new JsonFileStore(NullLogger<JsonFileStore>.Instance), new AppPaths { UserDataDirectory = Path.Combine(_directory, "data") });

        // Act
        viewModel.OnStartup = viewModel.StartupBehaviors.Single(choice => choice.Value == StartupBehavior.ReopenLastSolution);
        await viewModel.Saving;
        await nextRun.LoadAsync(TestContext.Current.CancellationToken);

        // Assert
        UserSettings.Default.OnStartup.ShouldBe(StartupBehavior.WelcomeScreen);
        nextRun.Current.OnStartup.ShouldBe(StartupBehavior.ReopenLastSolution);
    }

    [Fact(DisplayName = "Deve salvar e aplicar no editor assim que um campo mudar")]
    [Trait("Category", "Success")]
    public async Task ChangeField_ShouldUpdateServiceAndEditor()
    {
        // Arrange
        var editor = new EditorWorkspaceViewModel(_sync, settings: _service);
        var viewModel = new SettingsViewModel(_service, editor);

        // Act
        viewModel.Whitespace = viewModel.WhitespaceModes.Single(choice => choice.Value == WhitespaceMode.Off);
        await viewModel.Saving;
        viewModel.FontSize = 16;
        await viewModel.Saving;

        // Assert
        _service.Current.Whitespace.ShouldBe(WhitespaceMode.Off);
        _service.Current.FontSize.ShouldBe(16);
        editor.Settings.ShouldBe(_service.Current);
        File.Exists(_service.FilePath).ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve mostrar a indentação do arquivo atual e o .editorconfig de onde ela vem")]
    [Trait("Category", "Success")]
    public async Task IndentationNotice_FileCoveredByEditorConfig_ShouldShowSource()
    {
        // Arrange
        await File.WriteAllTextAsync(Path.Combine(_directory, ".editorconfig"), "root = true\n[*.cs]\nindent_style = tab\ntab_width = 8\n", TestContext.Current.CancellationToken);
        var file = Path.Combine(_directory, "A.cs");
        await File.WriteAllTextAsync(file, "class A {}", TestContext.Current.CancellationToken);
        var editor = new EditorWorkspaceViewModel(_sync, settings: _service);
        var viewModel = new SettingsViewModel(_service, editor) { RootDirectory = _directory };
        var before = viewModel.IndentationNotice;

        // Act
        await editor.OpenAsync(file);

        // Assert
        before.ShouldBeNull();
        viewModel.IndentationNotice.ShouldBe("A.cs: Tab: 8 · Definido por .editorconfig");
    }

    public async ValueTask DisposeAsync()
    {
        await _sync.DisposeAsync();
        Directory.Delete(_directory, recursive: true);
    }
}