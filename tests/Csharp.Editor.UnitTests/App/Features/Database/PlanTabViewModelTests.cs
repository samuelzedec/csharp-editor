using Csharp.Editor.App.Features.Database;
using Csharp.Editor.Core.Data;
using Csharp.Editor.UnitTests.Fakers.Core;

namespace Csharp.Editor.UnitTests.App.Features.Database;

public sealed class PlanTabViewModelTests
{
    private static readonly ExecutionPlan Plan = new(
        new PlanNode(0, "Hash Join", null, 1234.5, 2350, "Hash Cond: (c.cidade_id = ci.id)",
        [
            new PlanNode(1, "Seq Scan", "cliente", 800, 2350, null, []),
            new PlanNode(2, "Hash", null, 1.2, 8, null, [new PlanNode(3, "Seq Scan", "cidade", 1.08, 8, null, [])]),
        ]),
        [new PlanWarning(1, "Leitura completa de cliente (2.350 linhas)")]);

    private readonly PlanTabViewModel _tab = new(new OpenConnection(ConnectionProfileFaker.Of(DatabaseKind.PostgreSql).Generate(), "c1", OpenResultFaker.PostgreSql, "loja"));

    [Fact(DisplayName = "Deve achatar a árvore do plano com a operação recuada e marcar o passo com alerta")]
    [Trait("Category", "Success")]
    public void Apply_Plan_ShouldFlattenTreeWithIndentation()
    {
        // Act
        _tab.Apply(Plan);

        // Assert
        _tab.Grid.Rows.Select(row => row[0]).ShouldBe(["Hash Join", "└ Seq Scan  ⚠", "└ Hash", "  └ Seq Scan"]);
        _tab.Grid.Rows[0].Skip(2).Take(2).ShouldBe(["1.235", "2.350"]);
        _tab.Alerts.ShouldHaveSingleItem().ShouldBe(new PlanAlert(1, "Leitura completa de cliente (2.350 linhas)"));
    }

    [Fact(DisplayName = "Deve mostrar o detalhe inteiro do passo escolhido")]
    [Trait("Category", "Success")]
    public void Select_StepWithDetail_ShouldShowDetail()
    {
        // Arrange
        _tab.Apply(Plan);

        // Act
        _tab.Select(0);

        // Assert
        _tab.Detail.ShouldBe("Hash Cond: (c.cidade_id = ci.id)");
    }

    [Fact(DisplayName = "Deve mostrar o erro quando o plano não sai")]
    [Trait("Category", "Failed")]
    public void Fail_Error_ShouldShowMessageAndStopLoading()
    {
        // Arrange
        _tab.Start("select * from nada");

        // Act
        _tab.Fail("relação nada não existe");

        // Assert
        _tab.Error.ShouldBe("relação nada não existe");
        _tab.IsLoading.ShouldBeFalse();
        _tab.ToolTip.ShouldBe("select * from nada");
    }

    [Theory(DisplayName = "Deve escrever custo e linhas com milhar e casas só abaixo de um")]
    [Trait("Category", "Success")]
    [InlineData(1234567.4, "1.234.567")]
    [InlineData(0.25, "0,25")]
    [InlineData(null, "")]
    public void Amount_Values_ShouldFormat(double? value, string expected)
    {
        // Act
        var text = PlanTabViewModel.Amount(value);

        // Assert
        text.ShouldBe(expected);
    }
}