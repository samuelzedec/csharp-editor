using System.Text.Json;

using Csharp.Editor.App.Infrastructure;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.App.Features.Commands;

/// <summary>
/// Keymap efetivo (ADR-0009): preset embutido + sobrescritas do usuário em <c>keymap.json</c>, montado
/// fora da UI thread. O arquivo é vigiado: salvar à mão recompõe o keymap e dispara <see cref="Changed"/>
/// (numa thread de fundo; quem desenha deve voltar para a UI).
/// </summary>
internal sealed partial class KeymapProvider : IDisposable
{
    public const string DefaultResourceName = "Csharp.Editor.App.Keymaps.default.json";
    public const string DefaultPreset = "rider";
    public const string UserFileName = "keymap.json";

    private const string Template = """
        // Atalhos do usuário: valem por cima do preset e são aplicados ao salvar.
        // "key": teclas como "Mod+Shift+P" (Mod = Cmd no macOS, Ctrl nos demais); acorde: "Mod+K Mod+S".
        // "when" (opcional): editorFocus, explorerFocus, terminalFocus, testsFocus, claudeInput...
        // "remove" sem "key" tira todos os atalhos do comando; sem "when", de qualquer contexto.
        {
          "preset": "rider",
          "add": [
            // { "key": "Mod+Alt+L", "command": "code.formatDocument", "when": "editorFocus" }
          ],
          "remove": [
            // { "command": "tests.rerunLast" }
          ]
        }

        """;

    private readonly ILogger _logger;
    private readonly CommandRegistry? _commands;
    private readonly TimeSpan _reloadDelay;
    private readonly Lock _gate = new();
    private FileSystemWatcher? _watcher;
    private CancellationTokenSource? _scheduled;

    public KeymapProvider(ILogger<KeymapProvider> logger, AppPaths? paths = null, CommandRegistry? commands = null)
        : this(logger, paths is null ? null : Path.Combine(paths.UserDataDirectory, UserFileName), commands, TimeSpan.FromMilliseconds(300))
    {
    }

    internal KeymapProvider(ILogger logger, string? userFilePath, CommandRegistry? commands, TimeSpan reloadDelay)
    {
        (_logger, UserFilePath, _commands, _reloadDelay) = (logger, userFilePath, commands, reloadDelay);
    }

    /// <summary>Caminho do <c>keymap.json</c>; <c>null</c> quando não há diretório de dados (só o preset).</summary>
    public string? UserFilePath { get; }

    public Keymap? Current { get; private set; }

    /// <summary>Atalhos ignorados na última composição, para o aviso ao usuário.</summary>
    public IReadOnlyList<string> Problems { get; private set; } = [];

    /// <summary>Disparado depois de cada recomposição, numa thread de fundo.</summary>
    public event Action? Changed;

    /// <summary>Recarga agendada pelo arquivo vigiado (para testes).</summary>
    public Task Pending { get; private set; } = Task.CompletedTask;

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await ReloadAsync(cancellationToken);
        await Task.Run(StartWatching, cancellationToken);
    }

    public Task ReloadAsync(CancellationToken cancellationToken) => Task.Run(() =>
    {
        var problems = new List<string>();
        var isMacOS = OperatingSystem.IsMacOS();
        using var stream = typeof(KeymapProvider).Assembly.GetManifestResourceStream(DefaultResourceName)
            ?? throw new InvalidOperationException($"Recurso {DefaultResourceName} não encontrado.");
        var preset = Keymap.Load(stream, isMacOS, problems);
        if (preset.IsFailure)
        {
            LogInvalidKeymap(_logger, preset.Error.Message);
            return;
        }

        var user = ReadUserFile(problems);
        if (user?.Preset is { } name && !string.Equals(name, DefaultPreset, StringComparison.OrdinalIgnoreCase))
            problems.Add($"Preset desconhecido: {name}; usando {DefaultPreset}.");

        var keymap = Keymap.Compose(preset.Value.Bindings, user, isMacOS, id => _commands?.IsRegistered(id) ?? true, problems);
        foreach (var problem in problems)
            LogInvalidBinding(_logger, problem);

        (Current, Problems) = (keymap, problems);
        LogLoaded(_logger, keymap.Bindings.Count, problems.Count);
        Changed?.Invoke();
    }, cancellationToken);

    /// <summary>Cria o <c>keymap.json</c> com um modelo comentado quando ele ainda não existe; devolve o caminho.</summary>
    public Task<string?> EnsureUserFileAsync(CancellationToken cancellationToken) => Task.Run(() =>
    {
        if (UserFilePath is not { } path || File.Exists(path))
            return UserFilePath;

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporary, Template);
        File.Move(temporary, path, overwrite: false);
        return path;
    }, cancellationToken);

    private UserKeymapFile? ReadUserFile(List<string> problems)
    {
        if (UserFilePath is not { } path || !File.Exists(path))
            return null;

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize(stream, KeymapJsonContext.Default.UserKeymapFile);
        }
        catch (JsonException exception)
        {
            problems.Add($"{UserFileName} inválido, usando só o preset: {exception.Message}");
        }
        catch (IOException exception)
        {
            problems.Add($"Não foi possível ler {UserFileName}: {exception.Message}");
        }

        return null;
    }

    private void StartWatching()
    {
        if (UserFilePath is not { } path || _watcher is not null)
            return;

        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var watcher = new FileSystemWatcher(directory)
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
        };
        watcher.Changed += OnFileEvent;
        watcher.Created += OnFileEvent;
        watcher.Deleted += OnFileEvent;
        watcher.Renamed += OnFileEvent;
        watcher.EnableRaisingEvents = true;
        _watcher = watcher;
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        var renamedAway = e is RenamedEventArgs renamed && renamed.OldName == UserFileName;
        if (e.Name != UserFileName && !renamedAway)
            return;

        lock (_gate)
        {
            _scheduled?.Cancel();
            var scheduled = _scheduled = new CancellationTokenSource();
            Pending = ReloadLaterAsync(scheduled.Token);
        }
    }

    private async Task ReloadLaterAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(_reloadDelay, cancellationToken);
            await ReloadAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        lock (_gate)
            _scheduled?.Cancel();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Atalho ignorado no keymap: {Problem}")]
    private static partial void LogInvalidBinding(ILogger logger, string problem);

    [LoggerMessage(Level = LogLevel.Error, Message = "Keymap padrão inválido: {Reason}")]
    private static partial void LogInvalidKeymap(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Keymap carregado com {Count} atalhos e {Problems} problema(s)")]
    private static partial void LogLoaded(ILogger logger, int count, int problems);
}