using Csharp.Editor.Debugging.Running;

namespace Csharp.Editor.UnitTests.Debugging.Running;

public sealed class LaunchSettingsReaderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("launch-settings-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string ProjectWith(string? launchSettings)
    {
        var project = Path.Combine(_root, "App", "App.csproj");
        Directory.CreateDirectory(Path.Combine(_root, "App", "Properties"));
        if (launchSettings is not null)
            File.WriteAllText(LaunchSettingsReader.PathFor(project), launchSettings);

        return project;
    }

    [Fact(DisplayName = "Deve ler só os perfis Project, na ordem do arquivo, aceitando comentários e vírgula final")]
    [Trait("Category", "Success")]
    public async Task ReadAsync_ValidFile_ShouldReturnProjectProfiles()
    {
        // Arrange
        var project = ProjectWith("""
            {
              // perfis gerados pelo template
              "profiles": {
                "https": {
                  "commandName": "Project",
                  "applicationUrl": "https://localhost:7001;http://localhost:5001",
                  "environmentVariables": { "ASPNETCORE_ENVIRONMENT": "Development" },
                },
                "IIS Express": { "commandName": "IISExpress" },
                "console": { "commandName": "Project", "commandLineArgs": "--verbose" }
              }
            }
            """);

        // Act
        var result = await LaunchSettingsReader.ReadAsync(project, TestContext.Current.CancellationToken);

        // Assert
        var profiles = result.Value.ShouldNotBeNull();
        profiles.Select(profile => profile.Name).ShouldBe(["https", "console"]);
        profiles[0].ApplicationUrl.ShouldBe("https://localhost:7001;http://localhost:5001");
        profiles[0].EnvironmentVariables["ASPNETCORE_ENVIRONMENT"].ShouldBe("Development");
        profiles[1].CommandLineArgs.ShouldBe("--verbose");
        profiles[1].ApplicationUrl.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve devolver nenhum perfil quando o projeto não tem launchSettings.json")]
    [Trait("Category", "Success")]
    public async Task ReadAsync_NoFile_ShouldReturnEmpty()
    {
        // Arrange
        var project = ProjectWith(null);

        // Act
        var result = await LaunchSettingsReader.ReadAsync(project, TestContext.Current.CancellationToken);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve falhar com erro de validação quando o JSON é inválido")]
    [Trait("Category", "Failed")]
    public async Task ReadAsync_InvalidJson_ShouldFail()
    {
        // Arrange
        var project = ProjectWith("{ \"profiles\": ");

        // Act
        var result = await LaunchSettingsReader.ReadAsync(project, TestContext.Current.CancellationToken);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(LaunchSettingsReader.InvalidCode);
    }
}