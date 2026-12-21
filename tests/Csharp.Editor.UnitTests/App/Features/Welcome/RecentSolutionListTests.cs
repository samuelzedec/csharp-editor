using Csharp.Editor.App.Features.Welcome;

namespace Csharp.Editor.UnitTests.App.Features.Welcome;

public sealed class RecentSolutionListTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);

    [Fact(DisplayName = "Deve colocar a solução aberta no topo sem duplicar")]
    [Trait("Category", "Success")]
    public void Touch_ExistingPath_ShouldMoveToTop()
    {
        // Arrange
        var list = RecentSolutionList.Empty
            .Touch("/repo/A.slnx", "A", Now)
            .Touch("/repo/B.slnx", "B", Now.AddMinutes(1));

        // Act
        var touched = list.Touch("/REPO/a.slnx", "A", Now.AddMinutes(2));

        // Assert
        touched.Items.Select(item => item.Name).ShouldBe(["A", "B"]);
        touched.Items[0].LastOpened.ShouldBe(Now.AddMinutes(2));
    }

    [Fact(DisplayName = "Deve manter no máximo 20 recentes, descartando os mais antigos")]
    [Trait("Category", "Success")]
    public void Touch_BeyondLimit_ShouldKeepMostRecent()
    {
        // Arrange
        var list = RecentSolutionList.Empty;
        for (var i = 0; i < 25; i++)
            list = list.Touch($"/repo/S{i}.slnx", $"S{i}", Now.AddMinutes(i));

        // Act
        var items = list.Items;

        // Assert
        items.Count.ShouldBe(RecentSolutionList.MaxItems);
        items[0].Name.ShouldBe("S24");
        items[^1].Name.ShouldBe("S5");
    }

    [Fact(DisplayName = "Deve remover a solução da lista")]
    [Trait("Category", "Success")]
    public void Remove_ExistingPath_ShouldDrop()
    {
        // Arrange
        var list = RecentSolutionList.Empty.Touch("/repo/A.slnx", "A", Now).Touch("/repo/B.slnx", "B", Now);

        // Act
        var removed = list.Remove("/repo/A.slnx");

        // Assert
        removed.Items.Select(item => item.Name).ShouldBe(["B"]);
    }
}