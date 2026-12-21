using Csharp.Editor.App.Features.Commands;

namespace Csharp.Editor.UnitTests.App.Features.Commands;

public sealed class CommandRegistryTests
{
    [Fact(DisplayName = "Deve executar o comando registrado com o parâmetro recebido")]
    [Trait("Category", "Success")]
    public async Task ExecuteAsync_Registered_ShouldRunWithParameter()
    {
        // Arrange
        var registry = new CommandRegistry();
        object? received = null;
        registry.Register("solution.open", "Abrir solução…", parameter =>
        {
            received = parameter;
            return Task.CompletedTask;
        });

        // Act
        var executed = await registry.ExecuteAsync("solution.open", "/tmp/a.slnx");

        // Assert
        executed.ShouldBeTrue();
        received.ShouldBe("/tmp/a.slnx");
        registry.TitleOf("solution.open").ShouldBe("Abrir solução…");
    }

    [Fact(DisplayName = "Não deve executar comando indisponível nem desconhecido")]
    [Trait("Category", "Failed")]
    public async Task ExecuteAsync_UnavailableOrUnknown_ShouldReturnFalse()
    {
        // Arrange
        var registry = new CommandRegistry();
        var calls = 0;
        registry.Register("solution.close", "Fechar solução", _ =>
        {
            calls++;
            return Task.CompletedTask;
        }, _ => false);

        // Act
        var unavailable = await registry.ExecuteAsync("solution.close");
        var unknown = await registry.ExecuteAsync("nao.existe");

        // Assert
        unavailable.ShouldBeFalse();
        unknown.ShouldBeFalse();
        calls.ShouldBe(0);
    }

    [Fact(DisplayName = "Deve recusar registrar o mesmo id duas vezes")]
    [Trait("Category", "Failed")]
    public void Register_DuplicateId_ShouldThrow()
    {
        // Arrange
        var registry = new CommandRegistry();
        registry.Register("a.b", "A", _ => Task.CompletedTask);

        // Act
        var act = () => registry.Register("a.b", "B", _ => Task.CompletedTask);

        // Assert
        act.ShouldThrow<InvalidOperationException>();
    }

    [Fact(DisplayName = "Deve registrar a falha do comando sem propagar a exceção")]
    [Trait("Category", "Failed")]
    public async Task ExecuteAsync_Throwing_ShouldNotPropagate()
    {
        // Arrange
        var registry = new CommandRegistry();
        registry.Register("a.b", "A", _ => throw new InvalidOperationException("falhou"));

        // Act
        var executed = await registry.ExecuteAsync("a.b");

        // Assert
        executed.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve expor o comando como ICommand respeitando a disponibilidade")]
    [Trait("Category", "Success")]
    public void Command_Adapter_ShouldReflectAvailability()
    {
        // Arrange
        var registry = new CommandRegistry();
        var available = false;
        registry.Register("a.b", "A", _ => Task.CompletedTask, _ => available);
        var command = registry.Command("a.b");
        var changed = 0;
        command.CanExecuteChanged += (_, _) => changed++;

        // Act
        var before = command.CanExecute(null);
        available = true;
        registry.RefreshAvailability();

        // Assert
        before.ShouldBeFalse();
        command.CanExecute(null).ShouldBeTrue();
        changed.ShouldBe(1);
    }
}