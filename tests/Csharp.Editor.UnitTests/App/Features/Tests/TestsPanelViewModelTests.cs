using Csharp.Editor.App.Features.Tests;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Testing;
using Csharp.Editor.Protocol.Roslyn;
using Csharp.Editor.Testing.Session;
using Csharp.Editor.UnitTests.App.Features.Shell;

namespace Csharp.Editor.UnitTests.App.Features.Tests;

public sealed class TestsPanelViewModelTests
{
    private const string Trace = "   at Sample.Tests.CalcTests.Divide() in /work/Sample.Tests/CalcTests.cs:line 21\n   at System.RuntimeMethodHandle.InvokeMethod(Object target)";

    private static readonly SolutionTarget Target = new("/work", "/work/Sample.slnx", []);

    private readonly FakeTestSession _session = new();

    private TestsPanelViewModel CreateLoaded(params DiscoveredTest[] tests)
    {
        _session.Discovered.AddRange(tests);
        var viewModel = new TestsPanelViewModel(_session, new ShellHarness.InlineDispatcher());
        viewModel.SetTarget(Target);
        return viewModel;
    }

    private static string[] Names(TestsPanelViewModel viewModel) =>
        [.. viewModel.Rows.Select(row => $"{new string(' ', row.Depth)}{row.DisplayName}")];

    [Fact(DisplayName = "Deve descobrir ao abrir o painel e mostrar projeto, namespace, classe e métodos, com casos recolhidos")]
    [Trait("Category", "Success")]
    public async Task EnsureLoadedAsync_ShouldBuildTreeWithCasesCollapsed()
    {
        // Arrange
        var viewModel = CreateLoaded(
            FakeTestSession.Test("CalcTests", "Add"),
            FakeTestSession.Test("CalcTests", "Sum", "(1, 2)"),
            FakeTestSession.Test("CalcTests", "Sum", "(3, 4)"));

        // Act
        await viewModel.EnsureLoadedAsync();
        await viewModel.Operation;

        // Assert
        _session.Calls.ShouldBe(["load:/work/Sample.slnx"]);
        Names(viewModel).ShouldBe(["Sample.Tests", " Sample.Tests", "  CalcTests", "   Add", "   Sum"]);
        viewModel.Rows[^1].Glyph.ShouldBe("▸");
        viewModel.Rows[2].CountText.ShouldBe("0/3");
        viewModel.StatusText.ShouldBe("3 testes · 3 não executados");
    }

    [Fact(DisplayName = "Deve descobrir uma vez só, mesmo abrindo o painel de novo")]
    [Trait("Category", "Success")]
    public async Task EnsureLoadedAsync_Twice_ShouldLoadOnce()
    {
        // Arrange
        var viewModel = CreateLoaded(FakeTestSession.Test("CalcTests", "Add"));
        await viewModel.EnsureLoadedAsync();
        await viewModel.Operation;

        // Act
        await viewModel.EnsureLoadedAsync();

        // Assert
        _session.Calls.ShouldBe(["load:/work/Sample.slnx"]);
    }

    [Fact(DisplayName = "Deve somar contagem, duração e estado nos nós depois de executar tudo")]
    [Trait("Category", "Success")]
    public async Task RunAllAsync_ShouldAggregateTallies()
    {
        // Arrange
        var viewModel = CreateLoaded(FakeTestSession.Test("CalcTests", "Add"), FakeTestSession.Test("CalcTests", "Divide"), FakeTestSession.Test("CalcTests", "Skip"));
        _session.Outcomes["CalcTests.Divide"] = new TestCaseResult("CalcTests.Divide", TestOutcome.Failed, TimeSpan.FromMilliseconds(1500), ErrorMessage: "Esperado 2");
        _session.Outcomes["CalcTests.Skip"] = new TestCaseResult("CalcTests.Skip", TestOutcome.Skipped);

        // Act
        await viewModel.RunAllAsync();
        await viewModel.Operation;

        // Assert
        _session.Calls.ShouldBe(["load:/work/Sample.slnx", "runAll"]);
        var classRow = viewModel.Rows.Single(row => row.DisplayName == "CalcTests");
        classRow.Outcome.ShouldBe(TestOutcome.Failed);
        classRow.CountText.ShouldBe("1/3");
        classRow.DurationText.ShouldBe("1,5 s");
        viewModel.Rows.Single(row => row.DisplayName == "Add").IsPassed.ShouldBeTrue();
        viewModel.StatusText.ShouldBe("3 testes · 1 passou · 1 falhou · 1 ignorado");
        viewModel.CanRunFailed.ShouldBeTrue();
        viewModel.CanRerunLast.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve filtrar pela busca, mantendo os ancestrais do teste encontrado")]
    [Trait("Category", "Success")]
    public async Task SearchText_ShouldKeepMatchesAndAncestors()
    {
        // Arrange
        var viewModel = CreateLoaded(FakeTestSession.Test("CalcTests", "Add"), FakeTestSession.Test("TextTests", "Upper"));
        await viewModel.EnsureLoadedAsync();
        await viewModel.Operation;

        // Act
        viewModel.SearchText = "upp";

        // Assert
        Names(viewModel).ShouldBe(["Sample.Tests", " Sample.Tests", "  TextTests", "   Upper"]);
    }

    [Fact(DisplayName = "Deve mostrar só os que falharam com o filtro de estado, expandindo até eles")]
    [Trait("Category", "Success")]
    public async Task ShowFailed_ShouldShowOnlyFailedTests()
    {
        // Arrange
        var viewModel = CreateLoaded(FakeTestSession.Test("CalcTests", "Add"), FakeTestSession.Test("CalcTests", "Sum", "(1)"), FakeTestSession.Test("CalcTests", "Sum", "(2)"));
        _session.Outcomes["CalcTests.Sum(2)"] = new TestCaseResult("CalcTests.Sum(2)", TestOutcome.Failed);
        await viewModel.RunAllAsync();
        await viewModel.Operation;

        // Act
        viewModel.ShowFailed = true;

        // Assert
        Names(viewModel).ShouldBe(["Sample.Tests", " Sample.Tests", "  CalcTests", "   Sum", "    (2)"]);
        viewModel.Rows.Single(row => row.DisplayName == "CalcTests").CountText.ShouldBe("0/1");
    }

    [Fact(DisplayName = "Deve listar os traits descobertos e filtrar por eles")]
    [Trait("Category", "Success")]
    public async Task SelectedTrait_ShouldFilterByTrait()
    {
        // Arrange
        var viewModel = CreateLoaded(
            FakeTestSession.Test("CalcTests", "Add", traits: new TestTrait("Category", "Success")),
            FakeTestSession.Test("CalcTests", "Divide", traits: new TestTrait("Category", "Failed")));
        await viewModel.EnsureLoadedAsync();
        await viewModel.Operation;

        // Act
        viewModel.SelectedTrait = "Category=Failed";

        // Assert
        viewModel.TraitOptions.ShouldBe([TestsPanelViewModel.AllTraits, "Category=Failed", "Category=Success"]);
        viewModel.Rows.Select(row => row.DisplayName).ShouldContain("Divide");
        viewModel.Rows.Select(row => row.DisplayName).ShouldNotContain("Add");
    }

    [Fact(DisplayName = "Deve recolher e expandir um nó, preservando as linhas que não mudaram")]
    [Trait("Category", "Success")]
    public async Task Toggle_ShouldCollapseAndExpand()
    {
        // Arrange
        var viewModel = CreateLoaded(FakeTestSession.Test("CalcTests", "Add"), FakeTestSession.Test("TextTests", "Upper"));
        await viewModel.EnsureLoadedAsync();
        await viewModel.Operation;
        var textRow = viewModel.Rows.Single(row => row.DisplayName == "TextTests");
        var classRow = viewModel.Rows.Single(row => row.DisplayName == "CalcTests");

        // Act
        viewModel.Toggle(classRow);
        var collapsed = Names(viewModel);
        viewModel.Toggle(classRow);

        // Assert
        collapsed.ShouldBe(["Sample.Tests", " Sample.Tests", "  CalcTests", "  TextTests", "   Upper"]);
        Names(viewModel).ShouldContain("   Add");
        viewModel.Rows.Single(row => row.DisplayName == "TextTests").ShouldBeSameAs(textRow);
    }

    [Fact(DisplayName = "Deve mostrar mensagem, stack trace com linhas clicáveis e saída do teste selecionado")]
    [Trait("Category", "Success")]
    public async Task SelectedRow_FailedTest_ShouldShowDetailAndOpenFrame()
    {
        // Arrange
        var viewModel = CreateLoaded(FakeTestSession.Test("CalcTests", "Divide"));
        _session.Outcomes["CalcTests.Divide"] = new TestCaseResult("CalcTests.Divide", TestOutcome.Failed, TimeSpan.FromMilliseconds(12), "saída do teste", "Esperado 2, veio 3", Trace);
        await viewModel.RunAllAsync();
        await viewModel.Operation;
        (string Path, int Line)? opened = null;
        viewModel.NavigateRequested += (path, line) => opened = (path, line);

        // Act
        viewModel.SelectedRow = viewModel.Rows.Single(row => row.DisplayName == "Divide");
        var detail = viewModel.Detail.ShouldNotBeNull();
        viewModel.OpenFrame(detail.Frames[0]);

        // Assert
        detail.StateText.ShouldBe("Falhou em 12 ms");
        detail.Message.ShouldBe("Esperado 2, veio 3");
        detail.Output.ShouldBe("saída do teste");
        detail.Frames.Select(frame => frame.IsLink).ShouldBe([true, false]);
        opened.ShouldBe(("/work/Sample.Tests/CalcTests.cs", 21));
    }

    [Fact(DisplayName = "Deve executar os testes abaixo da seleção e repetir a mesma execução depois")]
    [Trait("Category", "Success")]
    public async Task RunSelectedAsync_ThenRerunLast_ShouldRunSameIds()
    {
        // Arrange
        var viewModel = CreateLoaded(FakeTestSession.Test("CalcTests", "Add"), FakeTestSession.Test("TextTests", "Upper"), FakeTestSession.Test("TextTests", "Lower"));
        await viewModel.EnsureLoadedAsync();
        await viewModel.Operation;
        viewModel.SelectedRow = viewModel.Rows.Single(row => row.DisplayName == "TextTests");

        // Act
        await viewModel.RunSelectedAsync();
        await viewModel.Operation;
        viewModel.SelectedRow = null;
        await viewModel.RerunLastAsync();
        await viewModel.Operation;

        // Assert
        _session.RunRequests.Count.ShouldBe(2);
        _session.RunRequests[0].ShouldNotBeNull().ShouldBe(["TextTests.Upper", "TextTests.Lower"], ignoreOrder: true);
        _session.RunRequests[1].ShouldBe(_session.RunRequests[0]);
    }

    [Fact(DisplayName = "Deve executar só os que falharam")]
    [Trait("Category", "Success")]
    public async Task RunFailedAsync_ShouldRunOnlyFailedIds()
    {
        // Arrange
        var viewModel = CreateLoaded(FakeTestSession.Test("CalcTests", "Add"), FakeTestSession.Test("CalcTests", "Divide"));
        _session.Outcomes["CalcTests.Divide"] = new TestCaseResult("CalcTests.Divide", TestOutcome.Failed);
        await viewModel.RunAllAsync();
        await viewModel.Operation;

        // Act
        await viewModel.RunFailedAsync();
        await viewModel.Operation;

        // Assert
        _session.RunRequests[^1].ShouldBe(["CalcTests.Divide"]);
    }

    [Fact(DisplayName = "Deve ficar ocupado durante a execução e cancelar pela sessão")]
    [Trait("Category", "Success")]
    public async Task Cancel_WhileRunning_ShouldCancelSessionAndFreePanel()
    {
        // Arrange
        var viewModel = CreateLoaded(FakeTestSession.Test("CalcTests", "Add"));
        await viewModel.EnsureLoadedAsync();
        await viewModel.Operation;
        _session.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = viewModel.RunAllAsync();
        var (canRun, canCancel) = (viewModel.CanRun, viewModel.CanCancel);

        // Act
        viewModel.Cancel();
        await viewModel.Operation;

        // Assert
        (canRun, canCancel).ShouldBe((false, true));
        _session.CancelCount.ShouldBe(1);
        viewModel.IsBusy.ShouldBeFalse();
        viewModel.Notice.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve mostrar o erro da descoberta no aviso do painel")]
    [Trait("Category", "Failed")]
    public async Task EnsureLoadedAsync_Failure_ShouldShowNotice()
    {
        // Arrange
        var viewModel = CreateLoaded(FakeTestSession.Test("CalcTests", "Add"));
        _session.LoadResult = Error.Failure("O build falhou.");

        // Act
        await viewModel.EnsureLoadedAsync();
        await viewModel.Operation;

        // Assert
        viewModel.Notice.ShouldBe("O build falhou.");
        viewModel.Rows.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve mostrar o progresso do build no status")]
    [Trait("Category", "Success")]
    public void StatusChanged_Building_ShouldShowProgress()
    {
        // Arrange
        var viewModel = CreateLoaded();

        // Act
        _session.RaiseStatus(new TestSessionStatus(TestSessionActivity.Building, new Csharp.Editor.Testing.Projects.BuildProgress(2, "Calc")));

        // Assert
        viewModel.StatusText.ShouldBe("Compilando… (2 projetos)");
    }

    [Fact(DisplayName = "Deve limpar árvore, resultados e ações ao fechar a solução")]
    [Trait("Category", "Success")]
    public async Task SetTarget_Null_ShouldClearPanel()
    {
        // Arrange
        var viewModel = CreateLoaded(FakeTestSession.Test("CalcTests", "Add"));
        await viewModel.RunAllAsync();
        await viewModel.Operation;

        // Act
        viewModel.SetTarget(null);

        // Assert
        viewModel.Rows.ShouldBeEmpty();
        viewModel.CanRun.ShouldBeFalse();
        viewModel.CanRerunLast.ShouldBeFalse();
        viewModel.StatusText.ShouldBeEmpty();
    }

    private static Csharp.Editor.App.Features.Tests.TestMarker Marker(string className, string? method)
    {
        var document = new AvaloniaEdit.Document.TextDocument("namespace Sample.Tests;\nclass X {}\n");
        return new Csharp.Editor.App.Features.Tests.TestMarker(document.CreateAnchor(0), "/work/Sample.Tests/" + className + ".cs", "Sample.Tests", className, method);
    }

    [Fact(DisplayName = "Deve descobrir antes e então executar os testes do marcador da classe")]
    [Trait("Category", "Success")]
    public async Task RunMarkerAsync_BeforeLoad_ShouldLoadThenRunMatchingTests()
    {
        // Arrange
        var viewModel = CreateLoaded(FakeTestSession.Test("CalcTests", "Add"), FakeTestSession.Test("CalcTests", "Sum"), FakeTestSession.Test("TextTests", "Upper"));

        // Act
        await viewModel.RunMarkerAsync(Marker("CalcTests", null));
        await viewModel.Operation;

        // Assert
        _session.Calls.ShouldBe(["load:/work/Sample.slnx", "run"]);
        _session.RunRequests.ShouldHaveSingleItem().ShouldNotBeNull().ShouldBe(["CalcTests.Add", "CalcTests.Sum"], ignoreOrder: true);
        viewModel.OutcomeOf(Marker("CalcTests", "Add")).ShouldBe(TestOutcome.Passed);
        viewModel.CanRerunLast.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve avisar quando o runner não tem testes para o marcador")]
    [Trait("Category", "Failed")]
    public async Task RunMarkerAsync_NoMatch_ShouldShowNotice()
    {
        // Arrange
        var viewModel = CreateLoaded(FakeTestSession.Test("CalcTests", "Add"));

        // Act
        await viewModel.RunMarkerAsync(Marker("CalcTests", "Removed"));
        await viewModel.Operation;

        // Assert
        _session.RunRequests.ShouldBeEmpty();
        viewModel.Notice.ShouldBe("O runner não encontrou testes para CalcTests.Removed.");
        viewModel.OutcomeOf(Marker("CalcTests", "Removed")).ShouldBe(TestOutcome.NotRun);
    }

    [Fact(DisplayName = "Deve agregar no marcador da classe o estado dos testes dela")]
    [Trait("Category", "Success")]
    public async Task OutcomeOf_ClassMarker_ShouldAggregate()
    {
        // Arrange
        var viewModel = CreateLoaded(FakeTestSession.Test("CalcTests", "Add"), FakeTestSession.Test("CalcTests", "Divide"));
        _session.Outcomes["CalcTests.Divide"] = new TestCaseResult("CalcTests.Divide", TestOutcome.Failed);
        var changes = 0;
        viewModel.StateChanged += () => changes++;

        // Act
        await viewModel.RunAllAsync();
        await viewModel.Operation;

        // Assert
        viewModel.OutcomeOf(Marker("CalcTests", null)).ShouldBe(TestOutcome.Failed);
        viewModel.OutcomeOf(Marker("CalcTests", "Add")).ShouldBe(TestOutcome.Passed);
        changes.ShouldBeGreaterThan(0);
    }
}