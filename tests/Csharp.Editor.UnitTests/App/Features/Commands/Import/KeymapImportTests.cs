using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Commands.Import;

namespace Csharp.Editor.UnitTests.App.Features.Commands.Import;

public sealed class KeymapImportTests : IDisposable
{
    private static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "App", "Features", "Commands", "Import", "Fixtures");

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"keymap-import-{Guid.NewGuid():N}");

    public KeymapImportTests() => Directory.CreateDirectory(_root);

    private static ExternalKeymap Read(string name) => KeymapSources.Read(Path.Combine(Fixtures, name)).Value!;

    private static string[] Additions(KeymapImportReport report) =>
        [.. report.File.Add!.Select(binding => $"{binding.Key} {binding.Command} {binding.When}".TrimEnd())];

    private static string[] Removals(KeymapImportReport report) =>
        [.. report.File.Remove!.Select(removal => $"{removal.Command} {removal.Key} {removal.When}".Trim())];

    [Fact(DisplayName = "Deve importar o keybindings.json do VS Code com acordes, remoções, when mapeado e só as diferenças do preset")]
    [Trait("Category", "Success")]
    public void VsCode_OnWindows_ShouldMapToVsCodePreset()
    {
        // Act
        var report = KeymapImporter.Build(Read("keybindings.json"), isMacOS: false, convertCtrlToCmd: false);

        // Assert
        report.Preset.ShouldBe("vscode");
        Additions(report).ShouldBe(
        [
            "Ctrl+Shift+F code.formatDocument editorFocus",
            "Ctrl+K Ctrl+T view.toggleTerminal",
            "Ctrl+Shift+E view.toggleProblems",
            "Ctrl+Left editor.save",
        ]);
        Removals(report).ShouldBe(["code.formatDocument Shift+Alt+F editorFocus"]);
        report.Mapped.ShouldContain("Ctrl+Space → editor.triggerCompletion (editorFocus)");
        report.Unmapped.Count.ShouldBe(2);
        report.Unmapped.ShouldContain(item => item.Contains("workbench.action.showAllSymbols"));
        report.Unmapped.ShouldContain(item => item.Contains("resourceExtname == .cs"));
        report.Ignored.ShouldHaveSingleItem().ShouldContain("'");
        report.Conflicts.ShouldHaveSingleItem().ShouldContain(CommandIds.ViewToggleExplorer);
        report.Reserved.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve oferecer Ctrl → Cmd para keymap do Windows no macOS e nunca aplicar atalho reservado pelo sistema")]
    [Trait("Category", "Success")]
    public void VsCode_OnMacOS_ShouldOfferCtrlToCmdAndSkipReserved()
    {
        // Act
        var preview = KeymapImporter.Preview(Read("keybindings.json"), isMacOS: true);

        // Assert
        preview.Original.Reserved.ShouldHaveSingleItem().ShouldStartWith("Ctrl+Left (editor.save)");
        var converted = preview.Converted.ShouldNotBeNull();
        converted.ConvertedCtrlToCmd.ShouldBeTrue();
        converted.Reserved.ShouldHaveSingleItem().ShouldStartWith("Cmd+Space (editor.triggerCompletion)");
        Additions(converted).ShouldContain("Cmd+K Cmd+T view.toggleTerminal");
        Additions(converted).ShouldContain("Cmd+Left editor.save");
    }

    [Fact(DisplayName = "Não deve oferecer Ctrl → Cmd para keymap que já é de macOS")]
    [Trait("Category", "Success")]
    public void Preview_MacKeymapOnMacOS_ShouldNotOfferConversion()
    {
        // Act
        var preview = KeymapImporter.Preview(Read(Path.Combine("jetbrains", "Minha Rider.xml")), isMacOS: true);

        // Assert
        preview.Converted.ShouldBeNull();
    }

    [Theory(DisplayName = "Deve importar o keymap do Rider seguindo a cadeia de pais, do .xml e do .zip do Export Settings")]
    [Trait("Category", "Success")]
    [InlineData("jetbrains/Minha Rider.xml")]
    [InlineData("rider-settings.zip")]
    public void Rider_ShouldFollowParentsAndReplaceActions(string fixture)
    {
        // Arrange
        var keymap = Read(fixture.Replace('/', Path.DirectorySeparatorChar));

        // Act
        var report = KeymapImporter.Build(keymap, isMacOS: true, convertCtrlToCmd: false);

        // Assert
        keymap.IsMacOS.ShouldBeTrue();
        report.Preset.ShouldBe(KeymapProvider.DefaultPreset);
        Removals(report).ShouldBe([CommandIds.CodeFormatDocument, CommandIds.EditorToggleComment, CommandIds.EditorGoToDefinition], ignoreOrder: true);
        Additions(report).ShouldBe(
        [
            "Cmd+Shift+F code.formatDocument editorFocus",
            "Cmd+/ editor.toggleComment editorFocus",
            "Ctrl+K Ctrl+C editor.toggleComment editorFocus",
        ], ignoreOrder: true);
        report.Mapped.ShouldContain($"{CommandIds.EditorGoToDefinition}: fica sem atalho.");
        report.Unmapped.ShouldHaveSingleItem().ShouldStartWith("Rerun");
        report.Conflicts.ShouldBeEmpty();
    }

    [Theory(DisplayName = "Deve escolher o preset de partida pelo keymap embutido que é o pai")]
    [Trait("Category", "Success")]
    [InlineData("$default", "rider")]
    [InlineData("Mac OS X 10.5+", "rider")]
    [InlineData("VSCode OSX", "vscode")]
    [InlineData("Visual Studio", "visualstudio")]
    public void PresetOf_ShouldFollowBuiltInParent(string parent, string preset) =>
        JetBrainsKeymapReader.PresetOf(parent).ShouldBe(preset);

    [Fact(DisplayName = "Deve importar o .vssettings do Visual Studio com escopos, remoções e nomes de tecla do Visual Studio")]
    [Trait("Category", "Success")]
    public void VisualStudio_ShouldMapScopesAndRemovals()
    {
        // Act
        var report = KeymapImporter.Build(Read("visualstudio.vssettings"), isMacOS: false, convertCtrlToCmd: false);

        // Assert
        report.Preset.ShouldBe("visualstudio");
        Additions(report).ShouldBe(
        [
            "Ctrl+Alt+F code.formatDocument editorFocus",
            "Ctrl+Shift+F5 tests.runAll",
            "Ctrl+Backspace editor.toggleComment editorFocus",
        ]);
        Removals(report).ShouldBe(["code.formatDocument Ctrl+K Ctrl+D editorFocus"]);
        report.Unmapped.Count.ShouldBe(2);
        report.Unmapped.ShouldContain(item => item.StartsWith("Build.BuildSolution", StringComparison.Ordinal));
        report.Unmapped.ShouldContain(item => item.Contains("escopo XAML Editor"));
    }

    [Fact(DisplayName = "Deve converter o .vssettings para o macOS removendo o acorde já com Cmd")]
    [Trait("Category", "Success")]
    public void VisualStudio_OnMacOS_ShouldConvertChords()
    {
        // Act
        var converted = KeymapImporter.Preview(Read("visualstudio.vssettings"), isMacOS: true).Converted.ShouldNotBeNull();

        // Assert
        Removals(converted).ShouldBe(["code.formatDocument Cmd+K Cmd+D editorFocus"]);
        Additions(converted).ShouldContain("Cmd+Alt+F code.formatDocument editorFocus");
    }

    [Theory(DisplayName = "Deve recusar arquivo de formato desconhecido ou inválido sem lançar exceção")]
    [Trait("Category", "Failed")]
    [InlineData("keymap.txt", "qualquer coisa")]
    [InlineData("keybindings.json", "{ \"key\": 1 }")]
    [InlineData("quebrado.vssettings", "<UserSettings>")]
    public void Read_InvalidFile_ShouldFail(string name, string content)
    {
        // Arrange
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, content);

        // Act
        var result = KeymapSources.Read(path);

        // Assert
        result.IsFailure.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve encontrar o VS Code e os produtos da JetBrains que têm keymaps nas pastas de configuração")]
    [Trait("Category", "Success")]
    public void Detect_ShouldListInstalledIdes()
    {
        // Arrange
        Directory.CreateDirectory(Path.Combine(_root, "Code", "User"));
        File.WriteAllText(Path.Combine(_root, "Code", "User", "keybindings.json"), "[]");
        Directory.CreateDirectory(Path.Combine(_root, "JetBrains", "Rider2025.3", "keymaps"));
        File.WriteAllText(Path.Combine(_root, "JetBrains", "Rider2025.3", "keymaps", "Meu.xml"), "<keymap name=\"Meu\" />");
        Directory.CreateDirectory(Path.Combine(_root, "JetBrains", "IntelliJIdea2025.3", "options"));

        // Act
        var found = KeymapSources.Detect(_root);

        // Assert
        found.Select(source => source.Title).ShouldBe(["VS Code", "Rider 2025.3"]);
    }

    [Fact(DisplayName = "Deve gravar a importação com cópia do keymap anterior e compor o mesmo keymap ao recarregar")]
    [Trait("Category", "Success")]
    public async Task ImportAsync_ShouldBackUpAndApply()
    {
        // Arrange
        var path = Path.Combine(_root, KeymapProvider.UserFileName);
        await File.WriteAllTextAsync(path, "// antigo\n{ \"preset\": \"rider\" }", TestContext.Current.CancellationToken);
        using var keymaps = new KeymapProvider(Microsoft.Extensions.Logging.Abstractions.NullLogger<KeymapProvider>.Instance, path, null, TimeSpan.FromMilliseconds(50));
        var report = KeymapImporter.Build(Read("keybindings.json"), isMacOS: OperatingSystem.IsMacOS(), convertCtrlToCmd: false);

        // Act
        await keymaps.ImportAsync(report, TestContext.Current.CancellationToken);

        // Assert
        (await File.ReadAllTextAsync($"{path}.bak", TestContext.Current.CancellationToken)).ShouldStartWith("// antigo");
        keymaps.PresetName.ShouldBe("vscode");
        keymaps.Problems.Where(problem => !problem.StartsWith("Conflito", StringComparison.Ordinal)).ShouldBeEmpty();
        keymaps.Current.ShouldNotBeNull().GestureFor(CommandIds.ViewToggleTerminal)!.Count.ShouldBe(2);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}