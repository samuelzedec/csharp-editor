using Microsoft.Extensions.Logging;

namespace Csharp.Editor.App.Features.Commands;

/// <summary>Carrega o keymap padrão (JSON embutido) fora da UI thread.</summary>
internal sealed partial class KeymapProvider(ILogger<KeymapProvider> logger)
{
    public const string DefaultResourceName = "Csharp.Editor.App.Keymaps.default.json";

    public Keymap? Current { get; private set; }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        var problems = new List<string>();
        var loaded = await Task.Run(() =>
        {
            using var stream = typeof(KeymapProvider).Assembly.GetManifestResourceStream(DefaultResourceName)
                ?? throw new InvalidOperationException($"Recurso {DefaultResourceName} não encontrado.");
            return Keymap.Load(stream, OperatingSystem.IsMacOS(), problems);
        }, cancellationToken);

        foreach (var problem in problems)
            LogInvalidBinding(logger, problem);

        if (loaded.IsFailure)
        {
            LogInvalidKeymap(logger, loaded.Error.Message);
            return;
        }

        Current = loaded.Value;
        LogLoaded(logger, loaded.Value.Bindings.Count);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Atalho ignorado no keymap: {Problem}")]
    private static partial void LogInvalidBinding(ILogger logger, string problem);

    [LoggerMessage(Level = LogLevel.Error, Message = "Keymap padrão inválido: {Reason}")]
    private static partial void LogInvalidKeymap(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Keymap carregado com {Count} atalhos")]
    private static partial void LogLoaded(ILogger logger, int count);
}