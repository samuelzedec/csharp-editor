using Csharp.Editor.App.Features.Menu;
using Csharp.Editor.UnitTests.App.Features.Shell;

namespace Csharp.Editor.UnitTests.App.Features.Menu;

public sealed class MainMenuTests : IAsyncDisposable
{
    private readonly ShellHarness _shell = new();

    [Theory(DisplayName = "Todo comando registrado deve estar em algum menu ou ter atalho no keymap padrão")]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Category", "Success")]
    public async Task RegisteredCommands_ShouldBeReachable(bool isMacOS)
    {
        // Arrange
        _ = _shell.CreateViewModel();
        await _shell.Keymaps.LoadAsync(TestContext.Current.CancellationToken);
        var inMenu = MainMenu.CommandIdsIn(MainMenu.Build(isMacOS)).ToHashSet(StringComparer.Ordinal);
        var withShortcut = _shell.Keymaps.Current!.Bindings.Select(binding => binding.CommandId).ToHashSet(StringComparer.Ordinal);

        // Act
        var unreachable = _shell.Commands.All
            .Select(command => command.Id)
            .Where(id => !inMenu.Contains(id) && !withShortcut.Contains(id) && !MainMenu.ReachableElsewhere.ContainsKey(id))
            .ToList();

        // Assert
        unreachable.ShouldBeEmpty();
    }

    [Theory(DisplayName = "Todo item do menu deve apontar para um comando registrado")]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Category", "Failed")]
    public void MenuItems_ShouldReferenceRegisteredCommands(bool isMacOS)
    {
        // Arrange
        _ = _shell.CreateViewModel();

        // Act
        var dangling = MainMenu.CommandIdsIn(MainMenu.Build(isMacOS)).Where(id => !_shell.Commands.IsRegistered(id)).ToList();

        // Assert
        dangling.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve pôr Sobre, Configurações e Sair no menu do aplicativo no macOS e em Arquivo/Ajuda nos demais")]
    [Trait("Category", "Success")]
    public void Build_PerPlatform_ShouldPlaceAppItems()
    {
        // Act
        var mac = MainMenu.Build(isMacOS: true);
        var others = MainMenu.Build(isMacOS: false);

        // Assert
        mac[0].Title.ShouldBe("App");
        MainMenu.CommandIdsIn(mac[0].Items).ShouldBe(["app.about", "settings.open", "keymap.openUserFile", "keymap.import", "app.quit"]);
        others.ShouldNotContain(group => group.Title == "App");
        MainMenu.CommandIdsIn(others.Single(group => group.Title == "Arquivo").Items).ShouldContain("app.quit");
        MainMenu.CommandIdsIn(others.Single(group => group.Title == "Ajuda").Items).ShouldBe(["app.about"]);
    }

    public ValueTask DisposeAsync() => _shell.DisposeAsync();
}