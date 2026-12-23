using Csharp.Editor.App.Features.Toasts;
using Csharp.Editor.UnitTests.Testing;

namespace Csharp.Editor.UnitTests.App.Features.Toasts;

public sealed class ToastCenterTests
{
    private readonly ManualTimeProvider _time = new();
    private readonly ToastCenter _toasts;

    public ToastCenterTests() => _toasts = new ToastCenter(time: _time);

    [Fact(DisplayName = "Deve sumir com o aviso depois do tempo e manter o erro por mais tempo")]
    [Trait("Category", "Success")]
    public void Show_TimeElapsed_ShouldExpire()
    {
        // Arrange
        _toasts.Info("salvo");
        _toasts.Error("falhou", "motivo");

        // Act
        _time.Advance(ToastCenter.NoticeDuration);
        var afterNotice = _toasts.Items.Select(toast => toast.Title).ToList();
        _time.Advance(ToastCenter.ErrorDuration - ToastCenter.NoticeDuration);

        // Assert
        afterNotice.ShouldBe(["falhou"]);
        _toasts.Items.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Não deve sumir com o ponteiro em cima, só depois que ele sair")]
    [Trait("Category", "Success")]
    public void Show_Held_ShouldWaitForRelease()
    {
        // Arrange
        _toasts.Error("falhou");
        var toast = _toasts.Items[0];
        toast.IsHeld = true;

        // Act
        _time.Advance(ToastCenter.ErrorDuration);
        var whileHeld = _toasts.Items.Count;
        toast.IsHeld = false;
        _time.Advance(ToastCenter.NoticeDuration);

        // Assert
        whileHeld.ShouldBe(1);
        _toasts.Items.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve trocar o aviso de mesmo título e limitar quantos ficam na tela")]
    [Trait("Category", "Success")]
    public void Show_RepeatedAndMany_ShouldReplaceAndCap()
    {
        // Act
        _toasts.Error("0", "primeiro");
        _toasts.Error("0", "segundo");
        var repeated = _toasts.Items.ShouldHaveSingleItem().Message;
        for (var index = 1; index <= ToastCenter.MaxVisible; index++)
            _toasts.Error($"{index}");

        // Assert
        repeated.ShouldBe("segundo");
        _toasts.Items.Select(toast => toast.Title).ShouldBe(["1", "2", "3", "4"]);
    }

    [Fact(DisplayName = "Deve tirar o aviso ao clicar em dispensar")]
    [Trait("Category", "Success")]
    public void Dismiss_Clicked_ShouldRemove()
    {
        // Arrange
        _toasts.Warning("cuidado");

        // Act
        _toasts.Items[0].DismissCommand.Execute(null);

        // Assert
        _toasts.Items.ShouldBeEmpty();
    }
}