using Avalonia.Input;

using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.UnitTests.Testing;

namespace Csharp.Editor.UnitTests.App.Features.Commands;

public sealed class DoubleShiftDetectorTests
{
    private readonly ManualTimeProvider _time = new();

    private bool Tap(DoubleShiftDetector detector, Key key = Key.LeftShift)
    {
        detector.Press(key, KeyModifiers.Shift);
        return detector.Release(key);
    }

    [Fact(DisplayName = "Deve reconhecer dois toques de Shift dentro da janela, inclusive Shift esquerdo e direito")]
    [Trait("Category", "Success")]
    public void TwoQuickTaps_ShouldTrigger()
    {
        // Arrange
        var detector = new DoubleShiftDetector(_time);

        // Act
        var first = Tap(detector);
        _time.Advance(TimeSpan.FromMilliseconds(200));
        var second = Tap(detector, Key.RightShift);
        var third = Tap(detector);

        // Assert
        first.ShouldBeFalse();
        second.ShouldBeTrue();
        third.ShouldBeFalse();
    }

    [Fact(DisplayName = "Não deve disparar com toques espaçados demais")]
    [Trait("Category", "Failed")]
    public void SlowTaps_ShouldNotTrigger()
    {
        // Arrange
        var detector = new DoubleShiftDetector(_time);

        // Act
        Tap(detector);
        _time.Advance(DoubleShiftDetector.Window + TimeSpan.FromMilliseconds(1));
        var second = Tap(detector);

        // Assert
        second.ShouldBeFalse();
    }

    [Fact(DisplayName = "Não deve disparar quando outra tecla entra no meio, como ao digitar maiúsculas")]
    [Trait("Category", "Failed")]
    public void OtherKeyInBetween_ShouldNotTrigger()
    {
        // Arrange
        var detector = new DoubleShiftDetector(_time);

        // Act
        Tap(detector);
        detector.Press(Key.LeftShift, KeyModifiers.Shift);
        detector.Press(Key.A, KeyModifiers.Shift);
        var typing = detector.Release(Key.LeftShift);
        Tap(detector);
        detector.Press(Key.B, KeyModifiers.None);
        var afterLetter = Tap(detector);

        // Assert
        typing.ShouldBeFalse();
        afterLetter.ShouldBeFalse();
    }
}