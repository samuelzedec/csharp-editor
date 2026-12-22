using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.Core.Agent;

namespace Csharp.Editor.App.Features.Claude;

/// <summary>Conta do Claude como o seletor mostra: organização (ou "Pessoal") e plano, com o comando ao lado.</summary>
internal sealed partial class ClaudeAccountOption(AgentAccount account) : ObservableObject
{
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public AgentAccount Account { get; } = account;

    public string Command => Account.Command;

    public string Title => Account.Organization ?? "Pessoal";

    public string Plan => Account.IsLoggedIn ? PlanName(Account.Plan) : "Não conectada";

    /// <summary>Comando e e-mail, para saber exatamente qual login está em uso.</summary>
    public string Detail => Account.Email is { } email ? $"{Account.CommandName}, {email}" : Account.CommandName;

    public bool IsLoggedIn => Account.IsLoggedIn;

    /// <summary><c>pro</c> → <c>Pro</c>; plano desconhecido aparece como veio.</summary>
    internal static string PlanName(string? plan) => plan?.ToLowerInvariant() switch
    {
        null or "" => "Assinatura",
        "pro" => "Pro",
        "max" => "Max",
        "team" => "Team",
        "enterprise" => "Enterprise",
        "free" => "Free",
        var other => char.ToUpperInvariant(other[0]) + other[1..],
    };
}