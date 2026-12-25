using Csharp.Editor.Core.Running;

namespace Csharp.Editor.UnitTests.Core.Running;

public sealed class RunConfigurationTests
{
    private static LaunchProfile Profile(string name) => new(name, null, new Dictionary<string, string>(), null);

    private static RunnableProject Project(string name, string[] frameworks, params LaunchProfile[] profiles) =>
        new(name, $"/s/{name}/{name}.csproj", frameworks, IsWeb: false, profiles);

    [Fact(DisplayName = "Deve criar uma configuração por framework e perfil, na ordem dos projetos")]
    [Trait("Category", "Success")]
    public void From_ProjectsWithFrameworksAndProfiles_ShouldCombineInOrder()
    {
        // Arrange
        var api = Project("Api", ["net11.0"], Profile("http"), Profile("https"));
        var multi = Project("Multi", ["net11.0", "net10.0"]);

        // Act
        var configurations = RunConfiguration.From([api, multi]);

        // Assert
        configurations.Select(configuration => configuration.DisplayName).ShouldBe(
            ["Api: http", "Api: https", "Multi (net11.0)", "Multi (net10.0)"]);
        configurations[3].Selection.ShouldBe(new RunSelection("/s/Multi/Multi.csproj", "net10.0", null));
    }

    [Fact(DisplayName = "Deve voltar à configuração salva quando ela ainda existe")]
    [Trait("Category", "Success")]
    public void Pick_SavedSelectionExists_ShouldReturnIt()
    {
        // Arrange
        var configurations = RunConfiguration.From([Project("Api", ["net11.0"], Profile("http"), Profile("https"))]);

        // Act
        var picked = RunConfiguration.Pick(configurations, new RunSelection("/s/Api/Api.csproj", "net11.0", "https"));

        // Assert
        picked.ShouldNotBeNull().Profile.ShouldNotBeNull().Name.ShouldBe("https");
    }

    [Fact(DisplayName = "Deve cair na primeira configuração quando a salva não existe mais")]
    [Trait("Category", "Failed")]
    public void Pick_SavedSelectionGone_ShouldReturnFirst()
    {
        // Arrange
        var configurations = RunConfiguration.From([Project("Console", ["net11.0"])]);

        // Act
        var picked = RunConfiguration.Pick(configurations, new RunSelection("/s/Removido/Removido.csproj", "net11.0", null));

        // Assert
        picked.ShouldBe(configurations[0]);
    }

    [Fact(DisplayName = "Não deve escolher nada quando não há configurações")]
    [Trait("Category", "Failed")]
    public void Pick_NoConfigurations_ShouldReturnNull()
    {
        // Act
        var picked = RunConfiguration.Pick([], null);

        // Assert
        picked.ShouldBeNull();
    }
}