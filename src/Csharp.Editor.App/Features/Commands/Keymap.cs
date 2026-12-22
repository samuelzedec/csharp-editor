using System.Text.Json;
using System.Text.Json.Serialization;

using Avalonia.Input;

using Csharp.Editor.Core.Common;

namespace Csharp.Editor.App.Features.Commands;

internal sealed record KeymapFile(IReadOnlyList<KeymapFileBinding> Bindings);

internal sealed record KeymapFileBinding(string Key, string Command, string? When);

/// <summary>
/// Sobrescritas do usuário em <c>keymap.json</c> (ADR-0009): preset de partida, atalhos acrescentados
/// e removidos. Remoção sem <c>key</c> tira todos os atalhos do comando; sem <c>when</c>, de qualquer contexto.
/// </summary>
internal sealed record UserKeymapFile(string? Preset, IReadOnlyList<KeymapFileBinding>? Add, IReadOnlyList<UserKeymapRemoval>? Remove);

internal sealed record UserKeymapRemoval(string Command, string? Key, string? When);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(KeymapFile))]
[JsonSerializable(typeof(UserKeymapFile))]
internal sealed partial class KeymapJsonContext : JsonSerializerContext;

internal sealed record KeyBinding(IReadOnlyList<KeyStroke> Strokes, string CommandId, string? Context);

/// <summary>Resultado de uma tecla: comando encontrado, início de acorde (aguardando a próxima) ou nada.</summary>
internal readonly record struct KeyResolution(string? CommandId, bool IsPending)
{
    public static readonly KeyResolution None = new(null, false);
    public static readonly KeyResolution Pending = new(null, true);
}

/// <summary>
/// Keymap efetivo (ADR-0009): atalho (com acordes) → id de comando, por contexto de foco.
/// Atalho do contexto atual vence o atalho global. Efetivo = preset + sobrescritas do usuário (<see cref="Compose"/>).
/// No terminal, <c>Ctrl+tecla</c> sem Shift é do programa (Ctrl+C, Ctrl+W, Ctrl+R…): atalhos
/// globais assim não valem ali, só os declarados para o contexto do terminal.
/// </summary>
internal sealed class Keymap
{
    private readonly IReadOnlyList<KeyBinding> _bindings;
    private readonly TimeProvider _time;
    private readonly List<KeyStroke> _pending = [];
    private long _pendingSince;

    public Keymap(IReadOnlyList<KeyBinding> bindings, TimeProvider? time = null)
    {
        _bindings = bindings;
        _time = time ?? TimeProvider.System;
    }

    public static readonly TimeSpan ChordTimeout = TimeSpan.FromSeconds(1.5);

    public IReadOnlyList<KeyBinding> Bindings => _bindings;

    public static Result<Keymap> Load(Stream json, bool isMacOS, ICollection<string> problems, TimeProvider? time = null)
    {
        KeymapFile? file;
        try
        {
            file = JsonSerializer.Deserialize(json, KeymapJsonContext.Default.KeymapFile);
        }
        catch (JsonException exception)
        {
            return Error.Validation($"Keymap inválido: {exception.Message}", "keymap_invalid_json");
        }

        var bindings = new List<KeyBinding>();
        foreach (var binding in file?.Bindings ?? [])
        {
            var strokes = KeyStroke.ParseSequence(binding.Key, isMacOS);
            if (strokes.IsFailure)
            {
                problems.Add(strokes.Error.Message);
                continue;
            }

            bindings.Add(new KeyBinding(strokes.Value, binding.Command, binding.When));
        }

        return new Keymap(bindings, time);
    }

    /// <summary>
    /// Aplica as sobrescritas do usuário sobre o preset: primeiro as remoções, depois os acréscimos.
    /// Entrada inválida (tecla, comando desconhecido, remoção que não acha nada) é ignorada e vai para
    /// <paramref name="problems"/>; o resto continua valendo.
    /// </summary>
    public static Keymap Compose(
        IReadOnlyList<KeyBinding> preset,
        UserKeymapFile? user,
        bool isMacOS,
        Func<string, bool> isKnownCommand,
        ICollection<string> problems,
        TimeProvider? time = null)
    {
        var bindings = preset.ToList();
        foreach (var removal in user?.Remove ?? [])
        {
            IReadOnlyList<KeyStroke>? strokes = null;
            if (removal.Key is { } key)
            {
                var parsed = KeyStroke.ParseSequence(key, isMacOS);
                if (parsed.IsFailure)
                {
                    problems.Add(parsed.Error.Message);
                    continue;
                }

                strokes = parsed.Value;
            }

            var removed = bindings.RemoveAll(binding =>
                binding.CommandId == removal.Command
                && (strokes is null || binding.Strokes.SequenceEqual(strokes))
                && (removal.When is null || binding.Context == removal.When));
            if (removed == 0)
                problems.Add($"Nenhum atalho de {removal.Command}{(removal.Key is null ? string.Empty : $" em {removal.Key}")} para remover.");
        }

        var additions = new List<KeyBinding>();
        foreach (var added in user?.Add ?? [])
        {
            if (!isKnownCommand(added.Command))
            {
                problems.Add($"Comando desconhecido: {added.Command}.");
                continue;
            }

            var strokes = KeyStroke.ParseSequence(added.Key, isMacOS);
            if (strokes.IsFailure)
            {
                problems.Add(strokes.Error.Message);
                continue;
            }

            additions.Add(new KeyBinding(strokes.Value, added.Command, added.When));
        }

        // Os atalhos do usuário vêm antes, para serem os mostrados em menus e tooltips.
        bindings.InsertRange(0, additions);

        return new Keymap(bindings, time);
    }

    /// <summary>Primeiro atalho do comando, para mostrar em tooltips e menus.</summary>
    public IReadOnlyList<KeyStroke>? GestureFor(string commandId) =>
        _bindings.FirstOrDefault(binding => binding.CommandId == commandId)?.Strokes;

    /// <param name="isAvailable">Filtra comandos registrados e disponíveis; atalho de comando indisponível não consome a tecla.</param>
    public KeyResolution Resolve(KeyStroke stroke, string? context, Func<string, bool> isAvailable)
    {
        if (IsModifierOnly(stroke.Key))
            return _pending.Count > 0 ? KeyResolution.Pending : KeyResolution.None;

        if (_pending.Count > 0 && _time.GetElapsedTime(_pendingSince) > ChordTimeout)
            _pending.Clear();

        _pending.Add(stroke);
        var candidates = _bindings
            .Where(binding => (binding.Context is null || binding.Context == context) && StartsWith(binding.Strokes, _pending) && isAvailable(binding.CommandId))
            .Where(binding => !(binding.Context is null && context == CommandContexts.Terminal && IsProgramControlKey(binding.Strokes[0])))
            .ToList();

        var exact = candidates
            .Where(binding => binding.Strokes.Count == _pending.Count)
            .OrderBy(binding => binding.Context is null ? 1 : 0)
            .FirstOrDefault();

        if (exact is not null)
        {
            _pending.Clear();
            return new KeyResolution(exact.CommandId, false);
        }

        if (candidates.Count > 0)
        {
            _pendingSince = _time.GetTimestamp();
            return KeyResolution.Pending;
        }

        var hadPending = _pending.Count > 1;
        _pending.Clear();
        return hadPending ? Resolve(stroke, context, isAvailable) : KeyResolution.None;
    }

    private static bool StartsWith(IReadOnlyList<KeyStroke> strokes, List<KeyStroke> prefix)
    {
        if (strokes.Count < prefix.Count)
            return false;

        for (var i = 0; i < prefix.Count; i++)
        {
            if (strokes[i] != prefix[i])
                return false;
        }

        return true;
    }

    private static bool IsProgramControlKey(KeyStroke stroke) =>
        stroke.Modifiers.HasFlag(KeyModifiers.Control) && !stroke.Modifiers.HasFlag(KeyModifiers.Shift) && !stroke.Modifiers.HasFlag(KeyModifiers.Meta);

    private static bool IsModifierOnly(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;
}