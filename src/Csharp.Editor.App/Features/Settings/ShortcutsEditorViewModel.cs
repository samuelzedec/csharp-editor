using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Infrastructure;

namespace Csharp.Editor.App.Features.Settings;

internal enum ShortcutOrigin
{
    Preset,
    User,
    Removed,
}

/// <summary>Um atalho de um comando, com a origem e o conflito (nulo se não há).</summary>
internal sealed record ShortcutEntry(KeyBinding Binding, ShortcutOrigin Origin, string Text, string? Conflict)
{
    public bool IsRemoved => Origin == ShortcutOrigin.Removed;

    public bool IsActive => !IsRemoved;

    public string OriginText => Origin switch
    {
        ShortcutOrigin.Preset => "preset",
        ShortcutOrigin.User => "seu",
        _ => "removido",
    };
}

internal sealed record ShortcutRow(string CommandId, string Title, IReadOnlyList<ShortcutEntry> Entries, bool IsCustomized)
{
    public string ShortcutsText => Entries.Where(entry => entry.IsActive).Select(entry => entry.Text).ToList() is { Count: > 0 } active ? string.Join(", ", active) : "—";

    public bool HasConflict => Entries.Any(entry => entry.Conflict is not null);
}

internal sealed record ContextChoice(string? Value, string Title)
{
    public override string ToString() => Title;
}

/// <summary>
/// Editor de atalhos da seção Atalhos: lista os comandos com os atalhos efetivos, busca por texto ou
/// por tecla e grava acréscimos, remoções e restaurações nas sobrescritas do usuário.
/// </summary>
internal sealed partial class ShortcutsEditorViewModel : ObservableObject
{
    private readonly KeymapProvider _keymaps;
    private readonly CommandRegistry _commands;
    private readonly bool _isMacOS;
    private readonly List<KeyStroke> _newStrokes = [];
    private IReadOnlyList<ShortcutRow> _all = [];
    private (KeyBinding Candidate, KeyBinding Other)? _pending;

    public ShortcutsEditorViewModel(KeymapProvider keymaps, CommandRegistry commands, IUiDispatcher ui, bool? isMacOS = null)
    {
        _keymaps = keymaps;
        _commands = commands;
        _isMacOS = isMacOS ?? OperatingSystem.IsMacOS();
        keymaps.Changed += () => ui.Post(Rebuild);
        Rebuild();
    }

    public IReadOnlyList<ContextChoice> Contexts { get; } =
    [
        new(null, "Em qualquer lugar"),
        new(CommandContexts.Editor, "Editor"),
        new(CommandContexts.Explorer, "Explorer"),
        new(CommandContexts.Terminal, "Terminal"),
        new(CommandContexts.Tests, "Testes"),
        new(CommandContexts.Database, "Banco de dados"),
        new(CommandContexts.Table, "Aba de tabela"),
        new(CommandContexts.TableFilter, "Filtro da tabela"),
        new(CommandContexts.DatabaseGrid, "Grade da tabela"),
        new(CommandContexts.ResultsGrid, "Grade de resultados"),
        new(CommandContexts.ClaudeInput, "Entrada do Claude"),
        new(CommandContexts.ReviewComment, "Comentário de revisão"),
        new(CommandContexts.Rename, "Renomear símbolo"),
        new(CommandContexts.ExplorerEdit, "Edição no explorer"),
        new(CommandContexts.TerminalRename, "Renomear terminal"),
        new(CommandContexts.Welcome, "Tela inicial"),
        new(CommandContexts.QuickPick, "Busca flutuante"),
        new(CommandContexts.SideBar, "Barra lateral"),
    ];

    [ObservableProperty]
    public partial IReadOnlyList<ShortcutRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    /// <summary>Tecla gravada para buscar: mostra os comandos cujo atalho começa por ela.</summary>
    [ObservableProperty]
    public partial KeyStroke? SearchStroke { get; private set; }

    public string SearchStrokeText => SearchStroke is { } stroke ? stroke.ToDisplayString(_isMacOS) : string.Empty;

    [ObservableProperty]
    public partial bool OnlyConflicts { get; set; }

    [ObservableProperty]
    public partial ShortcutRow? SelectedRow { get; set; }

    /// <summary>Gravar duas teclas (acorde) em vez de uma.</summary>
    [ObservableProperty]
    public partial bool IsChord { get; set; }

    [ObservableProperty]
    public partial ContextChoice? NewContext { get; set; }

    public string NewShortcutText => KeyStroke.ToDisplayString(_newStrokes, _isMacOS);

    public bool CanAdd => SelectedRow is not null && _newStrokes.Count > 0 && PendingConflict is null;

    /// <summary>Aviso de conflito do atalho sendo acrescentado; enquanto existe, espera a escolha.</summary>
    [ObservableProperty]
    public partial string? PendingConflict { get; private set; }

    /// <summary>Última gravação disparada (os testes aguardam por ela).</summary>
    public Task Saving { get; private set; } = Task.CompletedTask;

    public void RecordSearch(KeyStroke stroke) => SearchStroke = stroke;

    [RelayCommand]
    private void ClearSearchStroke() => SearchStroke = null;

    public void RecordNew(KeyStroke stroke)
    {
        if (!IsChord || _newStrokes.Count >= 2)
            _newStrokes.Clear();

        _newStrokes.Add(stroke);
        PendingConflict = null;
        _pending = null;
        OnPropertyChanged(nameof(NewShortcutText));
        OnPropertyChanged(nameof(CanAdd));
    }

    [RelayCommand]
    private Task AddAsync()
    {
        if (SelectedRow is not { } row || _newStrokes.Count == 0 || _keymaps.Current is not { } keymap)
            return Task.CompletedTask;

        var candidate = new KeyBinding([.. _newStrokes], row.CommandId, NewContext?.Value);
        if (Keymap.ConflictFor(candidate, keymap.Bindings) is { } other)
        {
            _pending = (candidate, other);
            var where = other.Context is null ? string.Empty : $" ({ContextTitle(other.Context)})";
            PendingConflict = $"{KeyStroke.ToDisplayString(other.Strokes, _isMacOS)} já é de \"{_commands.TitleOf(other.CommandId) ?? other.CommandId}\"{where}. "
                + "Manter os dois (vale o de contexto mais específico), substituir ou cancelar?";
            OnPropertyChanged(nameof(CanAdd));
            return Task.CompletedTask;
        }

        return Save(file => WithAdded(file, candidate, _isMacOS));
    }

    [RelayCommand]
    private Task KeepBothAsync() => _pending is { } pending ? Save(file => WithAdded(file, pending.Candidate, _isMacOS)) : Task.CompletedTask;

    [RelayCommand]
    private Task ReplaceAsync()
    {
        if (_pending is not { } pending)
            return Task.CompletedTask;

        var origin = OriginOf(pending.Other);
        return Save(file => WithAdded(WithoutBinding(file, pending.Other, origin, _isMacOS), pending.Candidate, _isMacOS));
    }

    [RelayCommand]
    private void CancelConflict()
    {
        _pending = null;
        PendingConflict = null;
        OnPropertyChanged(nameof(CanAdd));
    }

    [RelayCommand]
    private Task RemoveAsync(ShortcutEntry? entry) => entry is { IsActive: true } ? Save(file => WithoutBinding(file, entry.Binding, entry.Origin, _isMacOS)) : Task.CompletedTask;

    [RelayCommand]
    private Task RestoreEntryAsync(ShortcutEntry? entry) =>
        entry is { IsRemoved: true } ? Save(file => WithRestoredEntry(file, entry.Binding, _keymaps.PresetBindings, _isMacOS)) : Task.CompletedTask;

    [RelayCommand]
    private Task RestorePresetAsync() => SelectedRow is { } row ? Save(file => WithRestoredPreset(file, row.CommandId)) : Task.CompletedTask;

    /// <summary>Relê o keymap atual (ao abrir as configurações, ou quando o keymap muda).</summary>
    public void Rebuild()
    {
        var current = _keymaps.Current?.Bindings ?? [];
        var preset = _keymaps.PresetBindings;
        var user = _keymaps.UserFile;
        var conflicts = new Dictionary<KeyBinding, KeyBinding>(ReferenceEqualityComparer.Instance);
        foreach (var (first, second) in Keymap.Conflicts(current))
        {
            conflicts.TryAdd(first, second);
            conflicts.TryAdd(second, first);
        }

        _all = [.. _commands.All
            .Select(command =>
            {
                var entries = new List<ShortcutEntry>();
                foreach (var binding in current.Where(binding => binding.CommandId == command.Id).DistinctBy(Describe))
                {
                    var conflict = conflicts.TryGetValue(binding, out var other) ? $"Conflita com \"{_commands.TitleOf(other.CommandId) ?? other.CommandId}\"." : null;
                    entries.Add(new ShortcutEntry(binding, OriginOf(binding), Text(binding), conflict));
                }

                foreach (var removed in preset.Where(binding => binding.CommandId == command.Id && !current.Any(active => Same(active, binding))))
                    entries.Add(new ShortcutEntry(removed, ShortcutOrigin.Removed, Text(removed), null));

                var customized = user?.Add?.Any(added => added.Command == command.Id) == true || user?.Remove?.Any(removal => removal.Command == command.Id) == true;
                return new ShortcutRow(command.Id, command.Title, entries, customized);
            })
            .OrderBy(row => row.Title, StringComparer.CurrentCulture)];

        var selected = SelectedRow?.CommandId;
        ApplyFilter();
        SelectedRow = _all.FirstOrDefault(row => row.CommandId == selected);
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSearchStrokeChanged(KeyStroke? value)
    {
        OnPropertyChanged(nameof(SearchStrokeText));
        ApplyFilter();
    }

    partial void OnOnlyConflictsChanged(bool value) => ApplyFilter();

    partial void OnSelectedRowChanged(ShortcutRow? value)
    {
        if (value is not null && _newStrokes.Count == 0)
        {
            var context = _keymaps.PresetBindings.FirstOrDefault(binding => binding.CommandId == value.CommandId)?.Context;
            NewContext = Contexts.FirstOrDefault(choice => choice.Value == context) ?? Contexts[0];
        }

        OnPropertyChanged(nameof(CanAdd));
    }

    private void ApplyFilter()
    {
        IEnumerable<ShortcutRow> rows = _all;
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var text = SearchText.Trim();
            rows = rows.Where(row => row.Title.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                || row.CommandId.Contains(text, StringComparison.OrdinalIgnoreCase)
                || row.ShortcutsText.Contains(text, StringComparison.CurrentCultureIgnoreCase));
        }

        if (SearchStroke is { } stroke)
            rows = rows.Where(row => row.Entries.Any(entry => entry.IsActive && entry.Binding.Strokes[0] == stroke));

        if (OnlyConflicts)
            rows = rows.Where(row => row.HasConflict);

        Rows = [.. rows];
    }

    private Task Save(Func<UserKeymapFile, UserKeymapFile> change)
    {
        _pending = null;
        PendingConflict = null;
        _newStrokes.Clear();
        OnPropertyChanged(nameof(NewShortcutText));
        OnPropertyChanged(nameof(CanAdd));
        return Saving = _keymaps.UpdateUserFileAsync(change, CancellationToken.None);
    }

    private ShortcutOrigin OriginOf(KeyBinding binding) => _keymaps.PresetBindings.Any(preset => Same(preset, binding)) ? ShortcutOrigin.Preset : ShortcutOrigin.User;

    private string Text(KeyBinding binding) =>
        KeyStroke.ToDisplayString(binding.Strokes, _isMacOS) + (binding.Context is null ? string.Empty : $" · {ContextTitle(binding.Context)}");

    private string ContextTitle(string context) => Contexts.FirstOrDefault(choice => choice.Value == context)?.Title ?? context;

    private static string Describe(KeyBinding binding) => $"{string.Join(' ', binding.Strokes)}|{binding.Context}";

    private static bool Same(KeyBinding first, KeyBinding second) =>
        first.CommandId == second.CommandId && first.Context == second.Context && first.Strokes.SequenceEqual(second.Strokes);

    private static bool Matches(KeymapFileBinding added, KeyBinding binding, bool isMacOS) =>
        added.Command == binding.CommandId
        && added.When == binding.Context
        && added.KeyFor(isMacOS) is { } key
        && KeyStroke.ParseSequence(key, isMacOS) is { IsSuccess: true } parsed
        && parsed.Value.SequenceEqual(binding.Strokes);

    internal static UserKeymapFile WithAdded(UserKeymapFile file, KeyBinding binding, bool isMacOS) =>
        file with { Add = [.. file.Add ?? [], new KeymapFileBinding(KeyStroke.ToKeymapText(binding.Strokes, isMacOS), binding.CommandId, binding.Context)] };

    /// <summary>Tira um atalho: o do usuário sai da lista <c>add</c>; o do preset entra em <c>remove</c>.</summary>
    internal static UserKeymapFile WithoutBinding(UserKeymapFile file, KeyBinding binding, ShortcutOrigin origin, bool isMacOS) => origin == ShortcutOrigin.User
        ? file with { Add = [.. (file.Add ?? []).Where(added => !Matches(added, binding, isMacOS))] }
        : file with { Remove = [.. file.Remove ?? [], new UserKeymapRemoval(binding.CommandId, KeyStroke.ToKeymapText(binding.Strokes, isMacOS), binding.Context)] };

    /// <summary>Volta um atalho do preset que o usuário tinha removido (inclusive por um "remove" sem tecla).</summary>
    internal static UserKeymapFile WithRestoredEntry(UserKeymapFile file, KeyBinding binding, IReadOnlyList<KeyBinding> preset, bool isMacOS)
    {
        var removals = new List<UserKeymapRemoval>();
        foreach (var removal in file.Remove ?? [])
        {
            if (removal.Command != binding.CommandId || (removal.When is { } when && when != binding.Context))
            {
                removals.Add(removal);
                continue;
            }

            if (removal.Key is { } key)
            {
                if (KeyStroke.ParseSequence(key, isMacOS) is not { IsSuccess: true } parsed || !parsed.Value.SequenceEqual(binding.Strokes))
                    removals.Add(removal);

                continue;
            }

            removals.AddRange(preset
                .Where(other => other.CommandId == binding.CommandId && (removal.When is null || other.Context == removal.When) && !Same(other, binding))
                .Select(other => new UserKeymapRemoval(other.CommandId, KeyStroke.ToKeymapText(other.Strokes, isMacOS), other.Context)));
        }

        return file with { Remove = removals };
    }

    /// <summary>Apaga as sobrescritas do comando: volta exatamente ao preset.</summary>
    internal static UserKeymapFile WithRestoredPreset(UserKeymapFile file, string commandId) => file with
    {
        Add = [.. (file.Add ?? []).Where(added => added.Command != commandId)],
        Remove = [.. (file.Remove ?? []).Where(removal => removal.Command != commandId)],
    };
}