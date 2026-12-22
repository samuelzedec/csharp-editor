using Csharp.Editor.Core.Data;
using Csharp.Editor.Protocol.Data;

namespace Csharp.Editor.UnitTests.Protocol.Data;

public sealed class DataServerLauncherTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cse-launcher-" + Guid.NewGuid().ToString("n"));

    [Fact(DisplayName = "Deve achar o build mais recente do servidor subindo a partir da pasta")]
    [Trait("Category", "Success")]
    public void FindBuild_TwoBuilds_ShouldPickNewest()
    {
        // Arrange
        var old = Create("Debug", DateTime.UtcNow.AddHours(-1));
        var newest = Create("Release", DateTime.UtcNow);
        Create(Path.Combine("Release", "publish"), DateTime.UtcNow.AddHours(1));
        var start = Directory.CreateDirectory(Path.Combine(_root, "tests", "bin")).FullName;

        // Act
        var found = DataServerLauncher.FindBuild([start]);

        // Assert
        found.ShouldBe(newest);
        found.ShouldNotBe(old);
    }

    [Fact(DisplayName = "Deve rodar a dll pelo dotnet")]
    [Trait("Category", "Success")]
    public void CreateStartInfo_DllPath_ShouldUseDotnet()
    {
        // Arrange
        var dll = Create("Debug", DateTime.UtcNow);

        // Act
        var startInfo = DataServerLauncher.CreateStartInfo(new DataServerOptions(_root, []) { ServerPath = dll });

        // Assert
        startInfo.Value!.FileName.ShouldBe("dotnet");
        startInfo.Value.ArgumentList.ShouldBe([dll]);
        startInfo.Value.RedirectStandardInput.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve falhar com orientação quando o servidor não existir")]
    [Trait("Category", "Failed")]
    public void CreateStartInfo_MissingServer_ShouldFail()
    {
        // Act
        var startInfo = DataServerLauncher.CreateStartInfo(new DataServerOptions(_root, []) { ServerPath = Path.Combine(_root, "nada.dll") });

        // Assert
        startInfo.IsFailure.ShouldBeTrue();
        startInfo.Error.Code.ShouldBe(DataCodes.ServerNotFound);
    }

    private string Create(string configuration, DateTime writtenAt)
    {
        var directory = Directory.CreateDirectory(Path.Combine(_root, "src", DataServerOptions.AssemblyName, "bin", configuration, "net11.0"));
        var file = Path.Combine(directory.FullName, DataServerOptions.AssemblyName + ".dll");
        File.WriteAllText(file, string.Empty);
        File.SetLastWriteTimeUtc(file, writtenAt);
        return file;
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    [Fact(DisplayName = "Deve achar o servidor nos recursos do pacote .app quando não está ao lado do executável")]
    [Trait("Category", "Success")]
    public void Packaged_MacBundle_ShouldFindInResources()
    {
        // Arrange
        var macOs = Path.Combine(_root, "Csharp Editor.app", "Contents", "MacOS");
        var resources = Path.Combine(_root, "Csharp Editor.app", "Contents", "Resources", "data-server");
        Directory.CreateDirectory(macOs);
        Directory.CreateDirectory(resources);
        var dll = Path.Combine(resources, DataServerOptions.AssemblyName + ".dll");
        File.WriteAllText(dll, string.Empty);

        // Act
        var found = DataServerLauncher.Packaged(macOs);

        // Assert
        found.ShouldBe(dll);
    }

    [Fact(DisplayName = "Deve preferir o servidor ao lado do executável e não achar nada sem publicação")]
    [Trait("Category", "Success")]
    public void Packaged_BesideExecutable_ShouldWin()
    {
        // Arrange
        var empty = Path.Combine(_root, "vazio");
        var beside = Path.Combine(_root, "data-server");
        Directory.CreateDirectory(empty);
        Directory.CreateDirectory(beside);
        var dll = Path.Combine(beside, DataServerOptions.AssemblyName + ".dll");
        File.WriteAllText(dll, string.Empty);

        // Act
        var found = (DataServerLauncher.Packaged(_root), DataServerLauncher.Packaged(empty));

        // Assert
        found.ShouldBe((dll, null));
    }
}