using System.Text.Json;

using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Common;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.App.Features.Commands;

/// <summary>
/// Keymap efetivo (ADR-0009): preset embutido + sobrescritas do usuário em <c>keymap.json</c>, montado
/// fora da UI thread. O arquivo é vigiado: salvar à mão recompõe o keymap e dispara <see cref="Changed"/>
/// (numa thread de fundo; quem desenha deve voltar para a UI).
/// </summary>
/// <summary>Preset embutido: nome gravado no <c>keymap.json</c> e título mostrado nas configurações.</summary>
internal sealed record KeymapPreset(string Name, string Title)
{
    public override string ToString() => Title;
}

internal sealed partial class KeymapProvider : IDisposable
{
    public static readonly IReadOnlyList<KeymapPreset> Presets =
    [
        new(DefaultPreset, "Rider"),
        new("vscode", "VS Code"),
        new("visualstudio", "Visual Studio"),
    ];

    private const string CommonResource = "common";

    public const string DefaultPreset = "rider";
    public const string UserFileName = "keymap.json";

    private const string Template = """
        // Atalhos do usuário: valem por cima do preset e são aplicados ao salvar.
        // "key": teclas como "Mod+Shift+P" (Mod = Cmd no macOS, Ctrl nos demais); acorde: "Mod+K Mod+S".
        // "when" (opcional): editorFocus, explorerFocus, terminalFocus, testsFocus, claudeInput...
        // "remove" sem "key" tira todos os atalhos do comando; sem "when", de qualquer contexto.
        {
          "preset": "rider", // rider, vscode ou visualstudio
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

    /// <summary>Preset em uso (do <c>keymap.json</c>, ou o padrão).</summary>
    public string PresetName { get; private set; } = DefaultPreset;

    /// <summary>Atalhos do preset em uso, antes das sobrescritas do usuário.</summary>
    public IReadOnlyList<KeyBinding> PresetBindings { get; private set; } = [];

    /// <summary>Sobrescritas lidas do <c>keymap.json</c> na última recarga (nulo sem arquivo).</summary>
    public UserKeymapFile? UserFile { get; private set; }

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
        var user = ReadUserFile(problems);
        var preset = Presets.FirstOrDefault(known => string.Equals(known.Name, user?.Preset ?? DefaultPreset, StringComparison.OrdinalIgnoreCase));
        if (preset is null)
            problems.Add($"Preset desconhecido: {user?.Preset}; usando {DefaultPreset}.");

        var name = preset?.Name ?? DefaultPreset;
        var bindings = LoadPreset(name, isMacOS, problems);
        if (bindings.IsFailure)
        {
            LogInvalidKeymap(_logger, bindings.Error.Message);
            return;
        }

        var keymap = Keymap.Compose(bindings.Value, user, isMacOS, id => _commands?.IsRegistered(id) ?? true, problems);
        foreach (var problem in problems)
            LogInvalidBinding(_logger, problem);

        (Current, Problems, PresetName, PresetBindings, UserFile) = (keymap, problems, name, bindings.Value, user);
        LogLoaded(_logger, name, keymap.Bindings.Count, problems.Count);
        Changed?.Invoke();
    }, cancellationToken);

    /// <summary>Atalhos de um preset embutido: os do preset na frente, depois os comuns a todos.</summary>
    public static Result<IReadOnlyList<KeyBinding>> LoadPreset(string name, bool isMacOS, ICollection<string> problems)
    {
        var bindings = new List<KeyBinding>();
        foreach (var resource in (string[])[name, CommonResource])
        {
            using var stream = typeof(KeymapProvider).Assembly.GetManifestResourceStream($"Csharp.Editor.App.Keymaps.{resource}.json");
            if (stream is null)
                return Error.NotFound($"Preset de atalhos {resource} não encontrado.");

            var loaded = Keymap.Load(stream, isMacOS, problems);
            if (loaded.IsFailure)
                return loaded.Error;

            bindings.AddRange(loaded.Value.Bindings);
        }

        return bindings;
    }

    /// <summary>
    /// Grava o preset no <c>keymap.json</c> (criando o arquivo se preciso) sem mexer no resto do texto,
    /// para não perder comentários, e recompõe o keymap.
    /// </summary>
    public async Task SetPresetAsync(string name, CancellationToken cancellationToken)
    {
        if (UserFilePath is not { } path)
            return;

        await EnsureUserFileAsync(cancellationToken);
        await Task.Run(() =>
        {
            var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temporary, WithPreset(File.ReadAllText(path), name));
            File.Move(temporary, path, overwrite: true);
        }, cancellationToken);
        await ReloadAsync(cancellationToken);
    }

    /// <summary>
    /// Aplica uma importação: o <c>keymap.json</c> atual vai para <c>keymap.json.bak</c> e é
    /// substituído pelo preset e pelas sobrescritas importadas.
    /// </summary>
    public async Task ImportAsync(Import.KeymapImportReport report, CancellationToken cancellationToken)
    {
        if (UserFilePath is not { } path)
            return;

        await Task.Run(() =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path))
                File.Copy(path, $"{path}.bak", overwrite: true);

            var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temporary, ImportText(report));
            File.Move(temporary, path, overwrite: true);
        }, cancellationToken);
        await ReloadAsync(cancellationToken);
    }

    /// <summary>Texto do <c>keymap.json</c> importado: um atalho por linha, com o cabeçalho de sempre.</summary>
    internal static string ImportText(Import.KeymapImportReport report) => Format(
        report.File,
        [
            $"// Importado de {report.Source}{(report.ConvertedCtrlToCmd ? ", com Ctrl convertido em Cmd" : string.Empty)}. O arquivo anterior ficou em keymap.json.bak.",
            .. TemplateHeader,
        ]);

    private static IEnumerable<string> TemplateHeader => Template.Split('\n').TakeWhile(line => line.StartsWith("//", StringComparison.Ordinal));

    /// <summary>Grava o arquivo do usuário a partir do modelo: cabeçalho de comentários e um atalho por linha.</summary>
    internal static string Format(UserKeymapFile file, IEnumerable<string> header)
    {
        static string Optional(string name, string? value) => value is null ? string.Empty : $", \"{name}\": {Quote(value)}";
        static void List(System.Text.StringBuilder text, string name, IEnumerable<string> items, bool last)
        {
            var lines = items.ToList();
            var comma = last ? string.Empty : ",";
            if (lines.Count == 0)
            {
                text.AppendLine($"  \"{name}\": []{comma}");
                return;
            }

            text.AppendLine($"  \"{name}\": [");
            text.AppendJoin(",\n", lines.Select(line => $"    {line}"));
            text.AppendLine();
            text.AppendLine($"  ]{comma}");
        }

        var text = new System.Text.StringBuilder();
        foreach (var line in header)
            text.AppendLine(line);

        text.AppendLine("{");
        text.AppendLine($"  \"preset\": {Quote(file.Preset ?? DefaultPreset)},");
        List(text, "add", file.Add?.Select(binding => $"{{ {(binding.Key is null ? string.Empty : $"\"key\": {Quote(binding.Key)}, ")}\"command\": {Quote(binding.Command)}{Optional("when", binding.When)}{Optional("mac", binding.Mac)} }}") ?? [], last: false);
        List(text, "remove", file.Remove?.Select(removal => $"{{ \"command\": {Quote(removal.Command)}{Optional("key", removal.Key)}{Optional("when", removal.When)} }}") ?? [], last: true);
        text.AppendLine("}");
        return text.ToString();
    }

    /// <summary>String JSON legível: escapa só aspas, barra invertida e caracteres de controle.</summary>
    internal static string Quote(string value)
    {
        var text = new System.Text.StringBuilder(value.Length + 2).Append('"');
        foreach (var character in value)
        {
            _ = character switch
            {
                '"' => text.Append("\\\""),
                '\\' => text.Append("\\\\"),
                < ' ' => text.Append($"\\u{(int)character:x4}"),
                _ => text.Append(character),
            };
        }

        return text.Append('"').ToString();
    }

    /// <summary>
    /// Muda as sobrescritas do usuário e recompõe o keymap. O arquivo é regravado: os comentários do
    /// topo ficam, os de dentro das listas se perdem.
    /// </summary>
    public async Task UpdateUserFileAsync(Func<UserKeymapFile, UserKeymapFile> change, CancellationToken cancellationToken)
    {
        if (UserFilePath is not { } path)
            return;

        await Task.Run(() =>
        {
            var problems = new List<string>();
            var current = ReadUserFile(problems) ?? new UserKeymapFile(PresetName, [], []);
            var header = File.Exists(path)
                ? File.ReadLines(path).TakeWhile(line => line.TrimStart().StartsWith("//", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(line)).Where(line => line.Length > 0).ToList()
                : [.. TemplateHeader];

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temporary, Format(change(current with { Preset = current.Preset ?? PresetName }), header));
            File.Move(temporary, path, overwrite: true);
        }, cancellationToken);
        await ReloadAsync(cancellationToken);
    }

    /// <summary>Troca o valor de <c>"preset"</c>, ou o acrescenta logo depois do primeiro <c>{</c> fora de comentário.</summary>
    internal static string WithPreset(string json, string name)
    {
        var value = $"\"preset\": \"{name}\"";
        var existing = PresetProperty().Match(json);
        if (existing.Success)
            return string.Concat(json.AsSpan(0, existing.Index), value, json.AsSpan(existing.Index + existing.Length));

        var offset = 0;
        foreach (var line in json.Split('\n'))
        {
            var brace = line.TrimStart().StartsWith("//", StringComparison.Ordinal) ? -1 : line.IndexOf('{', StringComparison.Ordinal);
            if (brace >= 0)
                return json.Insert(offset + brace + 1, $"\n  {value},");

            offset += line.Length + 1;
        }

        return $"{{ {value} }}\n";
    }

    [System.Text.RegularExpressions.GeneratedRegex("\"preset\"\\s*:\\s*(null|\"(?:[^\"\\\\]|\\\\.)*\")")]
    private static partial System.Text.RegularExpressions.Regex PresetProperty();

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

    [LoggerMessage(Level = LogLevel.Error, Message = "Preset de atalhos inválido: {Reason}")]
    private static partial void LogInvalidKeymap(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Keymap carregado (preset {Preset}) com {Count} atalhos e {Problems} problema(s)")]
    private static partial void LogLoaded(ILogger logger, string preset, int count, int problems);
}