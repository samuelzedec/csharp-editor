using System.Windows.Input;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.App.Features.Commands;

internal sealed record RegisteredCommand(string Id, string Title, Func<object?, Task> Execute, Func<object?, bool>? CanExecute);

/// <summary>
/// Registro único das ações da IDE (ADR-0009). Botões, menus e atalhos executam por aqui, pelo id.
/// Tudo roda na UI thread; a ação em si é assíncrona e não bloqueia.
/// </summary>
internal sealed partial class CommandRegistry(ILogger<CommandRegistry>? logger = null)
{
    private readonly Dictionary<string, RegisteredCommand> _commands = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegistryCommand> _adapters = new(StringComparer.Ordinal);
    private readonly ILogger _logger = logger ?? NullLogger<CommandRegistry>.Instance;

    public IReadOnlyCollection<RegisteredCommand> All => _commands.Values;

    public void Register(string id, string title, Func<object?, Task> execute, Func<object?, bool>? canExecute = null)
    {
        if (!_commands.TryAdd(id, new RegisteredCommand(id, title, execute, canExecute)))
            throw new InvalidOperationException($"Comando '{id}' já registrado.");

        if (_adapters.TryGetValue(id, out var adapter))
            adapter.RaiseCanExecuteChanged();
    }

    public bool IsRegistered(string id) => _commands.ContainsKey(id);

    public string? TitleOf(string id) => _commands.TryGetValue(id, out var command) ? command.Title : null;

    public bool CanExecute(string id, object? parameter = null) =>
        _commands.TryGetValue(id, out var command) && (command.CanExecute?.Invoke(parameter) ?? true);

    /// <summary>Executa o comando; devolve <c>false</c> se ele não existir ou não estiver disponível.</summary>
    public async Task<bool> ExecuteAsync(string id, object? parameter = null)
    {
        if (!_commands.TryGetValue(id, out var command))
        {
            LogUnknownCommand(_logger, id);
            return false;
        }

        if (command.CanExecute?.Invoke(parameter) == false)
            return false;

        try
        {
            await command.Execute(parameter);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogCommandFailed(_logger, id, exception);
        }

        return true;
    }

    /// <summary><see cref="ICommand"/> para ligar botões e menus ao comando pelo id.</summary>
    public ICommand Command(string id)
    {
        if (!_adapters.TryGetValue(id, out var adapter))
            _adapters[id] = adapter = new RegistryCommand(this, id);

        return adapter;
    }

    /// <summary>Reavalia a disponibilidade dos comandos ligados a botões e menus.</summary>
    public void RefreshAvailability()
    {
        foreach (var adapter in _adapters.Values)
            adapter.RaiseCanExecuteChanged();
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Comando {CommandId} não registrado")]
    private static partial void LogUnknownCommand(ILogger logger, string commandId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falha ao executar o comando {CommandId}")]
    private static partial void LogCommandFailed(ILogger logger, string commandId, Exception exception);

    private sealed class RegistryCommand(CommandRegistry registry, string id) : ICommand
    {
        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter) => registry.CanExecute(id, parameter);

        public void Execute(object? parameter) => _ = registry.ExecuteAsync(id, parameter);

        public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}