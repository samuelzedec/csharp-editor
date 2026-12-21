using Csharp.Editor.App.Features.StatusBar;
using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Core.Workspace;

namespace Csharp.Editor.UnitTests.App.Features.StatusBar;

public sealed class StatusBarViewModelTests
{
    [Theory(DisplayName = "Deve exibir o status do servidor em português")]
    [InlineData(ServerStatus.Stopped, "Parado")]
    [InlineData(ServerStatus.Starting, "Iniciando")]
    [InlineData(ServerStatus.LoadingProjects, "Carregando projetos")]
    [InlineData(ServerStatus.Ready, "Pronto")]
    [InlineData(ServerStatus.Error, "Erro")]
    [Trait("Category", "Success")]
    public void StatusText_EachStatus_ShouldBeLocalized(ServerStatus status, string expected)
    {
        // Arrange
        var viewModel = new StatusBarViewModel();

        // Act
        viewModel.Status = status;

        // Assert
        viewModel.StatusText.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve mostrar título e mensagem da última operação em andamento")]
    [Trait("Category", "Success")]
    public void ApplyProgress_ActiveOperations_ShouldShowLatest()
    {
        // Arrange
        var viewModel = new StatusBarViewModel();
        var faker = new Faker();
        var latest = new ServerProgress(faker.Lorem.Word(), faker.Lorem.Sentence(), null);

        // Act
        viewModel.ApplyProgress([new ServerProgress(faker.Lorem.Word(), null, null), latest]);

        // Assert
        viewModel.ProgressText.ShouldBe($"{latest.Title}: {latest.Message}");
    }

    [Fact(DisplayName = "Deve limpar o progresso quando não houver operações")]
    [Trait("Category", "Success")]
    public void ApplyProgress_Empty_ShouldClear()
    {
        // Arrange
        var viewModel = new StatusBarViewModel();
        viewModel.ApplyProgress([new ServerProgress("Restaurar", null, null)]);

        // Act
        viewModel.ApplyProgress([]);

        // Assert
        viewModel.ProgressText.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve exibir linha e coluna a partir de um")]
    [Trait("Category", "Success")]
    public void CaretText_Position_ShouldBeOneBased()
    {
        // Arrange
        var viewModel = new StatusBarViewModel();

        // Act
        viewModel.Caret = new TextPosition(9, 4);

        // Assert
        viewModel.CaretText.ShouldBe("10:5");
    }

    [Fact(DisplayName = "Deve atualizar as contagens de erros e avisos")]
    [Trait("Category", "Success")]
    public void ApplyDiagnostics_Summary_ShouldUpdateCounts()
    {
        // Arrange
        var viewModel = new StatusBarViewModel();

        // Act
        viewModel.ApplyDiagnostics(new DiagnosticSummary(3, 7));

        // Assert
        viewModel.ErrorCount.ShouldBe(3);
        viewModel.WarningCount.ShouldBe(7);
    }
}
