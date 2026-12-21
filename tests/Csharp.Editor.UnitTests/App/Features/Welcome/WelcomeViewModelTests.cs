using Csharp.Editor.App.Features.Welcome;

namespace Csharp.Editor.UnitTests.App.Features.Welcome;

public sealed class WelcomeViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"welcome-{Guid.NewGuid():N}");

    public WelcomeViewModelTests() => Directory.CreateDirectory(_root);

    private string Solution(string name)
    {
        var path = Path.Combine(_root, $"{name}.slnx");
        File.WriteAllText(path, "<Solution />");
        return path;
    }

    [Fact(DisplayName = "Deve filtrar os recentes pelo nome enquanto digita")]
    [Trait("Category", "Success")]
    public async Task SearchText_Typed_ShouldFilterByName()
    {
        // Arrange
        var store = new InMemoryRecentStore();
        var viewModel = new WelcomeViewModel(store);
        await viewModel.RecordOpenedAsync(Solution("Lup"), "Lup", TestContext.Current.CancellationToken);
        await viewModel.RecordOpenedAsync(Solution("Reservou"), "Reservou", TestContext.Current.CancellationToken);

        // Act
        viewModel.SearchText = "lu";

        // Assert
        viewModel.Items.Select(item => item.Name).ShouldBe(["Lup"]);
        viewModel.ItemToOpen!.Name.ShouldBe("Lup");
    }

    [Fact(DisplayName = "Deve marcar como inexistente o recente cujo caminho sumiu")]
    [Trait("Category", "Failed")]
    public async Task LoadAsync_MissingPath_ShouldBeMarked()
    {
        // Arrange
        var missing = Path.Combine(_root, "sumiu.slnx");
        var store = new InMemoryRecentStore(RecentSolutionList.Empty.Touch(missing, "sumiu", DateTimeOffset.UtcNow).Touch(Solution("Ok"), "Ok", DateTimeOffset.UtcNow));
        var viewModel = new WelcomeViewModel(store);

        // Act
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        // Assert
        viewModel.Items.Single(item => item.Name == "sumiu").Exists.ShouldBeFalse();
        viewModel.Items.Single(item => item.Name == "Ok").Exists.ShouldBeTrue();
        viewModel.HasRecents.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve gravar a lista ao abrir e ao remover um recente")]
    [Trait("Category", "Success")]
    public async Task RecordAndRemove_ShouldPersist()
    {
        // Arrange
        var store = new InMemoryRecentStore();
        var viewModel = new WelcomeViewModel(store);
        await viewModel.RecordOpenedAsync(Solution("A"), "A", TestContext.Current.CancellationToken);
        await viewModel.RecordOpenedAsync(Solution("B"), "B", TestContext.Current.CancellationToken);

        // Act
        await viewModel.RemoveAsync(viewModel.Items.Single(item => item.Name == "A"), TestContext.Current.CancellationToken);

        // Assert
        store.Saved.Items.Select(item => item.Name).ShouldBe(["B"]);
        viewModel.Items.Select(item => item.Name).ShouldBe(["B"]);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class InMemoryRecentStore(RecentSolutionList? initial = null) : IRecentSolutionsStore
    {
        public RecentSolutionList Saved { get; private set; } = initial ?? RecentSolutionList.Empty;

        public Task<RecentSolutionList> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Saved);

        public Task SaveAsync(RecentSolutionList list, CancellationToken cancellationToken)
        {
            Saved = list;
            return Task.CompletedTask;
        }
    }
}