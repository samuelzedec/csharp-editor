using Csharp.Editor.App.Infrastructure;

namespace Csharp.Editor.UnitTests.App.Infrastructure;

public sealed class AppPathsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"paths-{Guid.NewGuid():N}");

    public AppPathsTests() => Directory.CreateDirectory(_root);

    [Fact(DisplayName = "Deve criar e usar logs/ no diretório de trabalho quando não há variável de ambiente")]
    [Trait("Category", "Success")]
    public void ResolveLogsDirectory_WritableWorkingDirectory_ShouldUseLocalLogs()
    {
        // Act
        var logs = AppPaths.ResolveLogsDirectory(null, _root, Path.Combine(_root, "user"));

        // Assert
        logs.ShouldBe(Path.Combine(_root, "logs"));
        Directory.Exists(logs).ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve preferir a pasta da variável de ambiente")]
    [Trait("Category", "Success")]
    public void ResolveLogsDirectory_EnvironmentVariable_ShouldWin()
    {
        // Act
        var logs = AppPaths.ResolveLogsDirectory("/caminho/da/variavel", _root, Path.Combine(_root, "user"));

        // Assert
        logs.ShouldBe("/caminho/da/variavel");
    }

    [Fact(DisplayName = "Deve cair na pasta de logs do usuário quando o diretório de trabalho não aceita escrita, como ao abrir pelo Finder")]
    [Trait("Category", "Failed")]
    public void ResolveLogsDirectory_UnwritableWorkingDirectory_ShouldFallBackToUserLogs()
    {
        // Arrange
        var notADirectory = Path.Combine(_root, "arquivo");
        File.WriteAllText(notADirectory, string.Empty);

        // Act
        var logs = AppPaths.ResolveLogsDirectory(string.Empty, notADirectory, Path.Combine(_root, "user"));

        // Assert
        logs.ShouldBe(Path.Combine(_root, "user"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}