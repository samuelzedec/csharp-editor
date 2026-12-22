using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.Core.Agent;

namespace Csharp.Editor.App.Features.Claude;

/// <summary>Uma opção dos seletores de modelo e de esforço do rodapé.</summary>
internal sealed partial class ClaudeChoice(string value, string label) : ObservableObject
{
    public string Value { get; } = value;

    public string Label { get; } = label;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>Nomes em pt-br e a lista mínima de quando o Claude Code ainda não disse o que a conta oferece.</summary>
internal static class ClaudeChoices
{
    public const string DefaultModel = "default";

    /// <summary>Aliases que o <c>--model</c> sempre aceita; a lista da conta substitui esta assim que chega.</summary>
    public static readonly IReadOnlyList<AgentModel> FallbackModels =
    [
        new(DefaultModel, "Padrão", null, AllEfforts),
        new("opus", "Opus", null, AllEfforts),
        new("sonnet", "Sonnet", null, AllEfforts),
        new("haiku", "Haiku", null, AllEfforts),
    ];

    private static IReadOnlyList<string> AllEfforts => ["low", "medium", "high", "xhigh", "max"];

    public static string ModelLabel(AgentModel model) => model.Value == DefaultModel ? "Padrão (recomendado)" : model.DisplayName;

    public static string EffortLabel(string effort) => effort switch
    {
        "low" => "Baixo",
        "medium" => "Médio",
        "high" => "Alto",
        "xhigh" => "Muito alto",
        "max" => "Máximo",
        _ => effort,
    };
}
/// <summary>Uma conexão vista pelo <c>db_query</c>: o nome para o cartão e o motivo da recusa, quando não pode.</summary>
internal sealed record DatabaseQueryCheck(string Name, string? Refusal);