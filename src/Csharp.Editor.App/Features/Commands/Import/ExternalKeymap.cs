namespace Csharp.Editor.App.Features.Commands.Import;

internal enum ShortcutChange
{
    /// <summary>Soma um atalho ao do preset.</summary>
    Add,

    /// <summary>Tira um atalho específico do preset.</summary>
    Remove,

    /// <summary>Os atalhos listados substituem todos os do comando (sem tecla: o comando fica sem atalho).</summary>
    Replace,
}

/// <summary>
/// Atalho lido de outra IDE. <c>Key</c> já vem na nossa sintaxe, com modificadores literais
/// (<c>Ctrl</c>, <c>Alt</c>, <c>Shift</c>, <c>Cmd</c>). Sem contexto mapeado, vale o contexto do
/// comando no preset; <c>UnmappedCondition</c> marca uma condição que não temos.
/// </summary>
internal sealed record ExternalShortcut(
    string Action,
    string? Key,
    ShortcutChange Change = ShortcutChange.Add,
    string? Context = null,
    bool UsesDefaultContext = true,
    string? UnmappedCondition = null);

/// <summary>Keymap de outra IDE já lido: preset de partida, sistema de origem e a tabela de ações do formato.</summary>
internal sealed record ExternalKeymap(
    string Source,
    string Preset,
    bool IsMacOS,
    IReadOnlyDictionary<string, string> Actions,
    IReadOnlyList<ExternalShortcut> Shortcuts,
    IReadOnlyList<string> Ignored);