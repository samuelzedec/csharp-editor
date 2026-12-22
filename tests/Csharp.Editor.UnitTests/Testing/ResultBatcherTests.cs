using Csharp.Editor.Core.Testing;
using Csharp.Editor.Testing.Session;

namespace Csharp.Editor.UnitTests.Testing;

public sealed class ResultBatcherTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    [Fact(DisplayName = "Deve entregar um lote só depois do intervalo, com o último resultado de cada teste")]
    [Trait("Category", "Success")]
    public void Add_ManyResults_ShouldDeliverLatestPerTestAfterInterval()
    {
        // Arrange
        var time = new ManualTimeProvider();
        List<IReadOnlyList<TestCaseResult>> batches = [];
        using var batcher = new ResultBatcher(Interval, batches.Add, time);

        // Act
        batcher.Add(new TestCaseResult("a", TestOutcome.Running));
        batcher.Add(new TestCaseResult("b", TestOutcome.Running));
        batcher.Add(new TestCaseResult("a", TestOutcome.Passed));
        time.Advance(TimeSpan.FromMilliseconds(99));
        var beforeInterval = batches.Count;
        time.Advance(TimeSpan.FromMilliseconds(1));

        // Assert
        beforeInterval.ShouldBe(0);
        batches.ShouldHaveSingleItem().ShouldBe([new TestCaseResult("a", TestOutcome.Passed), new TestCaseResult("b", TestOutcome.Running)], ignoreOrder: true);
    }

    [Fact(DisplayName = "Deve agendar um lote novo para o que chega depois de uma entrega")]
    [Trait("Category", "Success")]
    public void Add_AfterDelivery_ShouldScheduleAnotherBatch()
    {
        // Arrange
        var time = new ManualTimeProvider();
        List<IReadOnlyList<TestCaseResult>> batches = [];
        using var batcher = new ResultBatcher(Interval, batches.Add, time);
        batcher.Add(new TestCaseResult("a", TestOutcome.Passed));
        time.Advance(Interval);

        // Act
        batcher.Add(new TestCaseResult("b", TestOutcome.Failed));
        time.Advance(Interval);

        // Assert
        batches.Count.ShouldBe(2);
        batches[1].ShouldBe([new TestCaseResult("b", TestOutcome.Failed)]);
    }

    [Fact(DisplayName = "Deve entregar na hora ao esvaziar, e não entregar lote vazio")]
    [Trait("Category", "Success")]
    public void Flush_Pending_ShouldDeliverImmediatelyOnce()
    {
        // Arrange
        var time = new ManualTimeProvider();
        List<IReadOnlyList<TestCaseResult>> batches = [];
        using var batcher = new ResultBatcher(Interval, batches.Add, time);
        batcher.Add(new TestCaseResult("a", TestOutcome.Skipped));

        // Act
        batcher.Flush();
        batcher.Flush();
        time.Advance(Interval);

        // Assert
        batches.ShouldHaveSingleItem().ShouldBe([new TestCaseResult("a", TestOutcome.Skipped)]);
    }
}