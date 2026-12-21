using System.Text.Json;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.Protocol.Lsp.Client;
using Csharp.Editor.Protocol.Lsp.Messages;

namespace Csharp.Editor.UnitTests.Protocol.Lsp;

public sealed class WorkDoneProgressTrackerTests
{
    private static ProgressParams Progress(string token, string valueJson) =>
        JsonSerializer.Deserialize($$$"""{"token":"{{{token}}}","value":{{{valueJson}}}}""", LspJsonContext.Default.ProgressParams)!;

    [Fact(DisplayName = "Deve expor a operação iniciada e atualizar a mensagem no report")]
    [Trait("Category", "Success")]
    public void Apply_BeginThenReport_ShouldExposeUpdatedProgress()
    {
        // Arrange
        var faker = new Faker();
        var (token, title, message) = (faker.Random.Guid().ToString(), faker.Lorem.Word(), faker.Lorem.Sentence());
        var tracker = new WorkDoneProgressTracker();

        // Act
        tracker.Apply(Progress(token, $$$"""{"kind":"begin","title":"{{{title}}}","percentage":0}"""));
        var changed = tracker.Apply(Progress(token, $$$"""{"kind":"report","message":"{{{message}}}","percentage":50}"""));

        // Assert
        changed.ShouldBeTrue();
        tracker.Snapshot().ShouldBe([new ServerProgress(title, message, 50)]);
    }

    [Fact(DisplayName = "Deve remover a operação quando chegar o end")]
    [Trait("Category", "Success")]
    public void Apply_End_ShouldRemoveProgress()
    {
        // Arrange
        var token = new Faker().Random.Guid().ToString();
        var tracker = new WorkDoneProgressTracker();
        tracker.Apply(Progress(token, """{"kind":"begin","title":"Restaurar"}"""));

        // Act
        var changed = tracker.Apply(Progress(token, """{"kind":"end","message":"Restauração concluída"}"""));

        // Assert
        changed.ShouldBeTrue();
        tracker.Snapshot().ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve ignorar report de token desconhecido")]
    [Trait("Category", "Failed")]
    public void Apply_ReportForUnknownToken_ShouldNotChange()
    {
        // Arrange
        var tracker = new WorkDoneProgressTracker();

        // Act
        var changed = tracker.Apply(Progress(new Faker().Random.Guid().ToString(), """{"kind":"report","message":"x"}"""));

        // Assert
        changed.ShouldBeFalse();
        tracker.Snapshot().ShouldBeEmpty();
    }
}
