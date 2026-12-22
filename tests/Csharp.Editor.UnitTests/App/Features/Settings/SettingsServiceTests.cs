using Csharp.Editor.App.Features.Explorer;
using Csharp.Editor.App.Features.Settings;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Persistence;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.UnitTests.App.Features.Settings;

public sealed class SettingsServiceTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"settings-{Guid.NewGuid():N}");

    private SettingsService CreateService() =>
        new(new JsonFileStore(NullLogger<JsonFileStore>.Instance), new AppPaths { UserDataDirectory = _directory });

    [Fact(DisplayName = "Deve usar os padrões da spec quando não existir settings.json")]
    [Trait("Category", "Success")]
    public async Task LoadAsync_WithoutFile_ShouldUseDefaults()
    {
        // Arrange
        var service = CreateService();

        // Act
        await service.LoadAsync(TestContext.Current.CancellationToken);

        // Assert
        service.Current.InsertSpaces.ShouldBeTrue();
        service.Current.IndentSize.ShouldBe(4);
        service.Current.Whitespace.ShouldBe(WhitespaceMode.Always);
        service.Current.FontSize.ShouldBe(13);
        service.Current.FontFamily.ShouldStartWith("JetBrains Mono, Cascadia Code");
        service.Current.TerminalApplication.ShouldBeNull();
        service.Current.FolderClickMode.ShouldBe(FolderClickMode.SingleClick);
    }

    [Fact(DisplayName = "Deve aplicar na hora, avisar e gravar settings.json ao alterar")]
    [Trait("Category", "Success")]
    public async Task UpdateAsync_ChangedValue_ShouldNotifyAndPersist()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var service = CreateService();
        var notified = new List<UserSettings>();
        service.Changed += notified.Add;

        // Act
        await service.UpdateAsync(current => current with { Whitespace = WhitespaceMode.Selection, IndentSize = 2 }, cancellationToken);
        var reloaded = CreateService();
        await reloaded.LoadAsync(cancellationToken);

        // Assert
        notified.ShouldHaveSingleItem().Whitespace.ShouldBe(WhitespaceMode.Selection);
        reloaded.Current.ShouldBe(service.Current);
        (await File.ReadAllTextAsync(service.FilePath, cancellationToken)).ShouldContain("\"whitespace\": \"Selection\"");
    }

    [Fact(DisplayName = "Não deve avisar nem gravar quando nada mudar")]
    [Trait("Category", "Failed")]
    public async Task UpdateAsync_SameValue_ShouldDoNothing()
    {
        // Arrange
        var service = CreateService();
        var notified = 0;
        service.Changed += _ => notified++;

        // Act
        await service.UpdateAsync(current => current with { }, TestContext.Current.CancellationToken);

        // Assert
        notified.ShouldBe(0);
        File.Exists(service.FilePath).ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve guardar as contas extras do Claude sem espaços nem repetidas")]
    [Trait("Category", "Success")]
    public async Task UpdateAsync_ClaudeAccounts_ShouldNormalizeAndPersist()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var service = CreateService();
        var notified = 0;
        service.Changed += _ => notified++;

        // Act
        await service.UpdateAsync(current => current with { ClaudeAccounts = new TextList([" /opt/claude-a ", "", "/opt/claude-a", "/opt/claude-b"]) }, cancellationToken);
        await service.UpdateAsync(current => current with { ClaudeAccounts = new TextList(["/opt/claude-a", "/opt/claude-b"]) }, cancellationToken);
        var reloaded = CreateService();
        await reloaded.LoadAsync(cancellationToken);

        // Assert
        notified.ShouldBe(1);
        reloaded.Current.ClaudeAccounts.ShouldBe(["/opt/claude-a", "/opt/claude-b"]);
        reloaded.Current.ShouldBe(service.Current);
    }

    [Fact(DisplayName = "Deve corrigir valores fora da faixa num settings.json editado à mão")]
    [Trait("Category", "Failed")]
    public async Task LoadAsync_OutOfRangeValues_ShouldNormalize()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        Directory.CreateDirectory(_directory);
        var service = CreateService();
        await File.WriteAllTextAsync(service.FilePath, """{ "indentSize": 99, "fontSize": 2, "fontFamily": "  ", "terminalApplication": " " }""", cancellationToken);

        // Act
        await service.LoadAsync(cancellationToken);

        // Assert
        service.Current.IndentSize.ShouldBe(16);
        service.Current.FontSize.ShouldBe(8);
        service.Current.FontFamily.ShouldBe(UserSettings.DefaultFontFamily);
        service.Current.TerminalApplication.ShouldBeNull();
        service.Current.ShowLineNumbers.ShouldBeTrue();
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }
}