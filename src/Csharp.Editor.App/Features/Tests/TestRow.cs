using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.Core.Testing;

namespace Csharp.Editor.App.Features.Tests;

/// <summary>Linha da árvore de testes (lista plana com indentação, como no explorer).</summary>
internal sealed partial class TestRow(TestNode node, int depth) : ObservableObject
{
    private const double IndentStep = 14;

    public TestNode Node { get; private set; } = node;
    public string Key => Node.Key;
    public int Depth { get; } = depth;
    public double IndentWidth => Depth * IndentStep;
    public bool HasChildren => Node.Children.Count > 0;
    public string DisplayName => Node.DisplayName;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Glyph))]
    public partial bool IsExpanded { get; set; }

    public string Glyph => !HasChildren ? string.Empty : IsExpanded ? "▾" : "▸";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPassed), nameof(IsFailed), nameof(IsSkipped), nameof(IsRunning), nameof(IsCancelled), nameof(IsNotRun))]
    public partial TestOutcome Outcome { get; private set; }

    public bool IsPassed => Outcome == TestOutcome.Passed;
    public bool IsFailed => Outcome == TestOutcome.Failed;
    public bool IsSkipped => Outcome == TestOutcome.Skipped;
    public bool IsRunning => Outcome == TestOutcome.Running;
    public bool IsCancelled => Outcome == TestOutcome.Cancelled;
    public bool IsNotRun => Outcome == TestOutcome.NotRun;

    /// <summary>Passou/total, só em nós com filhos.</summary>
    [ObservableProperty]
    public partial string? CountText { get; private set; }

    [ObservableProperty]
    public partial string? DurationText { get; private set; }

    public TestTally Tally { get; private set; }

    /// <summary>Descoberta nova com o mesmo nó (mesma chave): troca o conteúdo e mantém a linha.</summary>
    public void Update(TestNode node, TestTally tally)
    {
        if (!ReferenceEquals(Node, node))
        {
            Node = node;
            OnPropertyChanged(nameof(DisplayName));
            OnPropertyChanged(nameof(HasChildren));
            OnPropertyChanged(nameof(Glyph));
        }

        Tally = tally;
        Outcome = tally.Outcome;
        CountText = HasChildren ? $"{tally.Passed}/{tally.Total}" : null;
        DurationText = tally.Duration is { } duration ? TestTally.FormatDuration(duration) : null;
    }
}