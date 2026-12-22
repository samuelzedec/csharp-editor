using Avalonia.Input;

using Csharp.Editor.App.Features.Commands;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.UnitTests.App.Features.Commands;

public sealed class KeymapProviderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"keymap-{Guid.NewGuid():N}");
    private readonly KeymapProvider _provider;

    public KeymapProviderTests()
    {
        Directory.CreateDirectory(_root);
        _provider = new KeymapProvider(NullLogger.Instance, Path.Combine(_root, KeymapProvider.UserFileName), null, TimeSpan.FromMilliseconds(20));
    }

    private string UserFile => Path.Combine(_root, KeymapProvider.UserFileName);

    private static KeyStroke ToggleTests => new(Key.D8, OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control);

    [Fact(DisplayName = "Deve usar só o preset quando não há keymap do usuário")]
    [Trait("Category", "Success")]
    public async Task LoadAsync_WithoutUserFile_ShouldUsePreset()
    {
        // Act
        await _provider.LoadAsync(TestContext.Current.CancellationToken);

        // Assert
        _provider.Problems.ShouldBeEmpty();
        _provider.Current.ShouldNotBeNull().GestureFor(CommandIds.ViewToggleTests).ShouldBe([ToggleTests]);
    }

    [Fact(DisplayName = "Deve manter o preset e avisar quando o keymap do usuário é JSON inválido ou pede preset desconhecido")]
    [Trait("Category", "Failed")]
    public async Task LoadAsync_InvalidUserFile_ShouldKeepPresetAndReport()
    {
        // Arrange
        await File.WriteAllTextAsync(UserFile, "{ \"add\": [ ", TestContext.Current.CancellationToken);

        // Act
        await _provider.LoadAsync(TestContext.Current.CancellationToken);
        var broken = _provider.Problems;
        await File.WriteAllTextAsync(UserFile, "{ \"preset\": \"emacs\" }", TestContext.Current.CancellationToken);
        await _provider.ReloadAsync(TestContext.Current.CancellationToken);

        // Assert
        broken.ShouldHaveSingleItem().ShouldContain("keymap.json inválido");
        _provider.Problems.ShouldHaveSingleItem().ShouldContain("emacs");
        _provider.Current.ShouldNotBeNull().GestureFor(CommandIds.ViewToggleTests).ShouldBe([ToggleTests]);
    }

    [Fact(DisplayName = "Deve recompor o keymap e avisar a mudança ao salvar o arquivo do usuário")]
    [Trait("Category", "Success")]
    public async Task SavingUserFile_ShouldReloadKeymap()
    {
        // Arrange
        await _provider.LoadAsync(TestContext.Current.CancellationToken);
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _provider.Changed += () => changed.TrySetResult();

        // Act
        await File.WriteAllTextAsync(UserFile, """{ "remove": [ { "command": "view.toggleTests" } ] }""", TestContext.Current.CancellationToken);
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        // Assert
        _provider.Current.ShouldNotBeNull().GestureFor(CommandIds.ViewToggleTests).ShouldBeNull();
    }

    [Fact(DisplayName = "Deve criar o keymap do usuário com um modelo comentado que carrega sem problemas, sem sobrescrever o existente")]
    [Trait("Category", "Success")]
    public async Task EnsureUserFileAsync_ShouldCreateValidTemplateOnce()
    {
        // Act
        var path = await _provider.EnsureUserFileAsync(TestContext.Current.CancellationToken);
        await _provider.ReloadAsync(TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(UserFile, "{}", TestContext.Current.CancellationToken);
        await _provider.EnsureUserFileAsync(TestContext.Current.CancellationToken);

        // Assert
        path.ShouldBe(UserFile);
        _provider.Problems.ShouldBeEmpty();
        (await File.ReadAllTextAsync(UserFile, TestContext.Current.CancellationToken)).ShouldBe("{}");
    }

    public void Dispose()
    {
        _provider.Dispose();
        Directory.Delete(_root, recursive: true);
    }
}