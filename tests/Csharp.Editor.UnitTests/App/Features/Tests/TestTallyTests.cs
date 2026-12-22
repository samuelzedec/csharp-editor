using Csharp.Editor.App.Features.Tests;
using Csharp.Editor.Core.Testing;

namespace Csharp.Editor.UnitTests.App.Features.Tests;

public sealed class TestTallyTests
{
    [Theory(DisplayName = "Deve escolher o estado mais importante do nó")]
    [Trait("Category", "Success")]
    [InlineData(new[] { TestOutcome.Passed, TestOutcome.Failed, TestOutcome.Running }, TestOutcome.Failed)]
    [InlineData(new[] { TestOutcome.Passed, TestOutcome.Running, TestOutcome.Cancelled }, TestOutcome.Running)]
    [InlineData(new[] { TestOutcome.Passed, TestOutcome.Cancelled, TestOutcome.NotRun }, TestOutcome.Cancelled)]
    [InlineData(new[] { TestOutcome.Passed, TestOutcome.NotRun, TestOutcome.Skipped }, TestOutcome.NotRun)]
    [InlineData(new[] { TestOutcome.Passed, TestOutcome.Skipped }, TestOutcome.Skipped)]
    [InlineData(new[] { TestOutcome.Passed, TestOutcome.Passed }, TestOutcome.Passed)]
    public void Outcome_ShouldFollowPriority(TestOutcome[] outcomes, TestOutcome expected)
    {
        // Arrange
        var tally = outcomes.Aggregate(default(TestTally), (total, outcome) => total + TestTally.Of(outcome, null));

        // Act
        var outcome = tally.Outcome;

        // Assert
        outcome.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve somar só as durações conhecidas")]
    [Trait("Category", "Success")]
    public void Add_ShouldSumKnownDurations()
    {
        // Arrange
        var tally = TestTally.Of(TestOutcome.Passed, TimeSpan.FromMilliseconds(20)) + TestTally.Of(TestOutcome.NotRun, null);

        // Act
        var duration = tally.Duration;

        // Assert
        duration.ShouldBe(TimeSpan.FromMilliseconds(20));
        (TestTally.Of(TestOutcome.NotRun, null) + TestTally.Of(TestOutcome.NotRun, null)).Duration.ShouldBeNull();
    }

    [Theory(DisplayName = "Deve formatar a duração em pt-br")]
    [Trait("Category", "Success")]
    [InlineData(12, "12 ms")]
    [InlineData(1460, "1,5 s")]
    [InlineData(125_000, "2 min 5 s")]
    public void FormatDuration_ShouldUsePortuguese(int milliseconds, string expected) =>
        TestTally.FormatDuration(TimeSpan.FromMilliseconds(milliseconds)).ShouldBe(expected);

    [Fact(DisplayName = "Deve resumir só os estados que aparecem")]
    [Trait("Category", "Success")]
    public void Summary_ShouldListNonZeroStates()
    {
        // Arrange
        var tally = TestTally.Of(TestOutcome.Passed, null) + TestTally.Of(TestOutcome.Passed, null) + TestTally.Of(TestOutcome.Failed, null);

        // Act
        var summary = tally.Summary();

        // Assert
        summary.ShouldBe("3 testes · 2 passaram · 1 falhou");
    }
}