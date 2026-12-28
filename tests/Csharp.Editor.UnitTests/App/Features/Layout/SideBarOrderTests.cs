using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Layout;

namespace Csharp.Editor.UnitTests.App.Features.Layout;

public sealed class SideBarOrderTests
{
    private const string Explorer = CommandIds.ViewToggleExplorer;
    private const string Problems = CommandIds.ViewToggleProblems;
    private const string Terminal = CommandIds.ViewToggleTerminal;
    private const string Tests = CommandIds.ViewToggleTests;
    private const string Database = CommandIds.ViewToggleDatabase;
    private const string Run = CommandIds.ViewToggleRun;
    private const string Debug = CommandIds.ViewToggleDebug;
    private const string Results = CommandIds.ViewToggleResults;
    private const string Claude = CommandIds.ClaudeToggle;

    [Fact(DisplayName = "Deve usar a ordem padrão quando o layout salvo não tem ordem")]
    [Trait("Category", "Success")]
    public void Resolve_WithoutSavedOrder_ShouldReturnDefault()
    {
        // Act
        var order = SideBarOrder.Resolve(null, null);

        // Assert
        order.Top.ShouldBe([Explorer, Database]);
        order.Bottom.ShouldBe([Problems, Terminal, Tests, Run, Debug, Results, Claude]);
    }

    [Fact(DisplayName = "Deve descartar id desconhecido ou repetido e pôr ferramenta que falta no fim do grupo padrão")]
    [Trait("Category", "Failed")]
    public void Resolve_UnknownRepeatedOrMissingIds_ShouldFixOrder()
    {
        // Act
        var order = SideBarOrder.Resolve(["tool.removida", Claude], [Terminal, Claude, Problems]);

        // Assert
        order.Top.ShouldBe([Claude, Explorer, Database]);
        order.Bottom.ShouldBe([Terminal, Problems, Tests, Run, Debug, Results]);
    }

    [Fact(DisplayName = "Deve pôr o Terminal acima de Problemas ao soltá-lo na primeira fenda do grupo de baixo")]
    [Trait("Category", "Success")]
    public void Move_TerminalAboveProblems_ShouldReorderBottom()
    {
        // Act
        var order = SideBarOrder.Default.Move(Terminal, SideBarGroup.Bottom, 0);

        // Assert
        order.Bottom.ShouldBe([Terminal, Problems, Tests, Run, Debug, Results, Claude]);
        order.Top.ShouldBe([Explorer, Database]);
    }

    [Fact(DisplayName = "Deve contar a fenda com o ícone ainda no lugar antigo ao descer no mesmo grupo")]
    [Trait("Category", "Success")]
    public void Move_DownInsideGroup_ShouldDiscountOldPosition()
    {
        // Act
        var order = SideBarOrder.Default.Move(Problems, SideBarGroup.Bottom, 2);
        var last = SideBarOrder.Default.Move(Problems, SideBarGroup.Bottom, 7);

        // Assert
        order.Bottom.ShouldBe([Terminal, Problems, Tests, Run, Debug, Results, Claude]);
        last.Bottom.ShouldBe([Terminal, Tests, Run, Debug, Results, Claude, Problems]);
    }

    [Fact(DisplayName = "Deve mover entre os grupos e aceitar soltar num grupo vazio")]
    [Trait("Category", "Success")]
    public void Move_BetweenGroups_ShouldMoveAndAcceptEmptyGroup()
    {
        // Act
        var up = SideBarOrder.Default.Move(Claude, SideBarGroup.Top, 0);
        var emptyTop = SideBarOrder.Default.Move(Explorer, SideBarGroup.Bottom, 1).Move(Database, SideBarGroup.Bottom, 1);
        var back = emptyTop.Move(Tests, SideBarGroup.Top, 0);

        // Assert
        up.Top.ShouldBe([Claude, Explorer, Database]);
        up.Bottom.ShouldBe([Problems, Terminal, Tests, Run, Debug, Results]);
        emptyTop.Top.ShouldBeEmpty();
        emptyTop.Bottom.ShouldBe([Problems, Database, Explorer, Terminal, Tests, Run, Debug, Results, Claude]);
        back.Top.ShouldBe([Tests]);
    }

    [Fact(DisplayName = "Não deve mudar nada ao mover um id que não está na barra ou com fenda fora da faixa")]
    [Trait("Category", "Failed")]
    public void Move_UnknownIdOrOutOfRange_ShouldKeepOrClamp()
    {
        // Act
        var unknown = SideBarOrder.Default.Move("tool.inexistente", SideBarGroup.Top, 0);
        var clamped = SideBarOrder.Default.Move(Explorer, SideBarGroup.Bottom, 99);

        // Assert
        unknown.ShouldBeSameAs(SideBarOrder.Default);
        clamped.Bottom[^1].ShouldBe(Explorer);
    }
}