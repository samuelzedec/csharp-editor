using Csharp.Editor.App.Features.Running;
using Csharp.Editor.Core.Running;
using Csharp.Editor.Debugging.Running;
using Csharp.Editor.Protocol.Roslyn;

using NSubstitute;

namespace Csharp.Editor.UnitTests.App.Features.Running;

public sealed class RunBarViewModelTests
{
    private const string Solution = "/s/App.slnx";

    private static readonly SolutionTarget Target = new("/s", Solution, []);

    private static RunnableProject Project(string name, params string[] profiles) =>
        new(name, $"/s/{name}/{name}.csproj", ["net11.0"], IsWeb: false,
            [.. profiles.Select(profile => new LaunchProfile(profile, null, new Dictionary<string, string>(), null))]);

    private static IRunnableProjectLocator Locator(params RunnableProject[] projects)
    {
        var locator = Substitute.For<IRunnableProjectLocator>();
        locator.FindAsync(Solution, Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<RunnableProject>>(projects));
        return locator;
    }

    [Fact(DisplayName = "Deve listar as configurações e voltar à última escolhida na solução")]
    [Trait("Category", "Success")]
    public async Task LoadAsync_SavedSelection_ShouldSelectIt()
    {
        // Arrange
        var store = new InMemoryRunSelectionStore();
        await store.SaveAsync(RunSelections.Empty.With(Solution, new RunSelection("/s/Api/Api.csproj", "net11.0", "https")), TestContext.Current.CancellationToken);
        var viewModel = new RunBarViewModel(Locator(Project("Api", "http", "https"), Project("Worker")), store);

        // Act
        await viewModel.LoadAsync(Target);

        // Assert
        viewModel.Configurations.Select(configuration => configuration.DisplayName).ShouldBe(["Api: http", "Api: https", "Worker"]);
        viewModel.Selected.ShouldNotBeNull().DisplayName.ShouldBe("Api: https");
        viewModel.IsLoading.ShouldBeFalse();
        viewModel.HasConfigurations.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve salvar por solução a configuração que o usuário escolhe")]
    [Trait("Category", "Success")]
    public async Task Selected_UserChoice_ShouldBeSaved()
    {
        // Arrange
        var store = new InMemoryRunSelectionStore();
        var viewModel = new RunBarViewModel(Locator(Project("Api"), Project("Worker")), store);
        await viewModel.LoadAsync(Target);

        // Act
        viewModel.Selected = viewModel.Configurations[1];

        // Assert
        store.Saved.Of(Solution).ShouldBe(new RunSelection("/s/Worker/Worker.csproj", "net11.0", null));
    }

    [Fact(DisplayName = "Não deve salvar a escolha automática feita ao carregar")]
    [Trait("Category", "Success")]
    public async Task LoadAsync_AutomaticPick_ShouldNotSave()
    {
        // Arrange
        var store = new InMemoryRunSelectionStore();
        var viewModel = new RunBarViewModel(Locator(Project("Api")), store);

        // Act
        await viewModel.LoadAsync(Target);

        // Assert
        viewModel.Selected.ShouldNotBeNull();
        store.Saved.Solutions.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve mostrar o aviso e não abrir a lista quando a solução não tem executáveis")]
    [Trait("Category", "Failed")]
    public async Task LoadAsync_NoExecutables_ShouldShowPlaceholder()
    {
        // Arrange
        var viewModel = new RunBarViewModel(Locator(), new InMemoryRunSelectionStore());
        await viewModel.LoadAsync(Target);

        // Act
        viewModel.OpenSelector();

        // Assert
        viewModel.Selected.ShouldBeNull();
        viewModel.Placeholder.ShouldBe("Nenhum projeto executável");
        viewModel.IsSelectorOpen.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve esquecer as configurações ao fechar a solução")]
    [Trait("Category", "Success")]
    public async Task Clear_AfterLoad_ShouldEmpty()
    {
        // Arrange
        var store = new InMemoryRunSelectionStore();
        var viewModel = new RunBarViewModel(Locator(Project("Api")), store);
        await viewModel.LoadAsync(Target);

        // Act
        viewModel.Clear();

        // Assert
        viewModel.Configurations.ShouldBeEmpty();
        viewModel.Selected.ShouldBeNull();
        store.Saved.Solutions.ShouldBeEmpty();
    }
}