namespace Csharp.Editor.UnitTests.App.Features.Commands;

public sealed class ShortcutArchitectureTests
{
    private static readonly string[] Forbidden = ["KeyDown", "KeyBindings", "HotKey", "KeyGesture", "KeyUp"];

    [Fact(DisplayName = "Nenhum atalho deve ser tratado fora do roteador de teclado (ADR-0009)")]
    [Trait("Category", "Success")]
    public void AppSources_ShouldHandleShortcutsOnlyInKeyboardRouter()
    {
        // Arrange
        var appDirectory = Path.Combine(FindRepositoryRoot(), "src", "Csharp.Editor.App");
        var sources = Directory.EnumerateFiles(appDirectory, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".axaml", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => Path.GetFileName(path) != "KeyboardRouter.cs");

        // MenuBuilder só converte o atalho do keymap em KeyGesture para exibir no menu. No macOS o menu
        // nativo também o usa como key equivalent, mas executa o mesmo comando pelo registro.
        // TerminalView usa o KeyDown como entrada de texto para o shell (setas, Enter, Ctrl+C viram
        // bytes do PTY), não como atalho: o roteador roda antes, na fase túnel (ADR-0014).
        // ResultGrid usa o KeyDown só para mover a célula com setas, Page Up/Down, Home e End sem
        // modificador, como um ListBox faz; atalhos da grade (copiar, seguir a chave) vêm do keymap.
        // ShortcutRecorder grava a tecla pressionada no editor de atalhos (E4 da Fase 1D): só registra
        // a tecla no view model, nenhuma ação roda dali.
        var allowed = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [Path.Combine("Features", "Database", "ResultGrid.cs")] = "KeyDown",
            [Path.Combine("Features", "Menu", "MenuBuilder.cs")] = "KeyGesture",
            [Path.Combine("Features", "Terminal", "TerminalView.cs")] = "KeyDown",
            [Path.Combine("Features", "Settings", "ShortcutRecorder.cs")] = "KeyDown",
        };

        // Act
        var offenders = sources
            .SelectMany(path => Forbidden.Where(term => File.ReadAllText(path).Contains(term, StringComparison.Ordinal)).Where(term => !(allowed.TryGetValue(Path.GetRelativePath(appDirectory, path), out var exception) && exception == term))
                .Select(term => $"{Path.GetRelativePath(appDirectory, path)}: {term}"))
            .ToList();

        // Assert
        offenders.ShouldBeEmpty();
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Csharp.Editor.slnx")))
                return directory.FullName;
        }

        throw new InvalidOperationException("Raiz do repositório não encontrada.");
    }
}