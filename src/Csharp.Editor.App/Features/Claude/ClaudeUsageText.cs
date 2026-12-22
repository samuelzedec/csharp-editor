using System.Globalization;

using Csharp.Editor.Core.Agent;

namespace Csharp.Editor.App.Features.Claude;

/// <summary>Uma linha dos detalhes de uso: o que é e quanto.</summary>
internal sealed record ClaudeUsageRow(string Label, string Value);

/// <summary>Um limite do plano nos detalhes de uso.</summary>
internal sealed record ClaudeLimitRow(string Label, double Fraction, string Percent, string? Reset, bool IsHigh);

/// <summary>Números e prazos do uso do Claude em pt-br, sem depender da cultura da máquina.</summary>
internal static class ClaudeUsageText
{
    public const double HighLimit = 0.8;

    private static readonly string[] Weekdays = ["dom.", "seg.", "ter.", "qua.", "qui.", "sex.", "sáb."];

    /// <summary><c>412</c>, <c>9,6 mil</c>, <c>152 mil</c>, <c>1,2 mi</c>.</summary>
    public static string Tokens(long tokens) => tokens switch
    {
        < 1_000 => tokens.ToString(CultureInfo.InvariantCulture),
        < 100_000 => $"{Decimal(tokens / 1_000d)} mil",
        < 1_000_000 => $"{Math.Round(tokens / 1_000d).ToString(CultureInfo.InvariantCulture)} mil",
        _ => $"{Decimal(tokens / 1_000_000d)} mi",
    };

    /// <summary>Percentual inteiro; abaixo de 1%, mas acima de zero, mostra <c>&lt;1%</c>.</summary>
    public static string Percent(double fraction) => fraction is > 0 and < 0.005
        ? "<1%"
        : $"{Math.Round(fraction * 100).ToString(CultureInfo.InvariantCulture)}%";

    /// <summary><c>renova às 17:40</c>, <c>renova amanhã às 09:00</c>, <c>renova seg. às 09:00</c>.</summary>
    public static string Reset(DateTimeOffset resetsAt, TimeZoneInfo zone, DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(resetsAt, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        return (local.Date - today).Days switch
        {
            <= 0 => $"renova às {time}",
            1 => $"renova amanhã às {time}",
            < 7 => $"renova {Weekdays[(int)local.DayOfWeek]} às {time}",
            _ => $"renova em {local.ToString("dd/MM", CultureInfo.InvariantCulture)} às {time}",
        };
    }

    /// <summary>Nome em pt-br de uma parte da janela; o que não é conhecido fica com o nome que o agente deu.</summary>
    public static string PartName(AgentContextPart part) => part.Id switch
    {
        "system_prompt" => "Prompt do sistema",
        "system_tools" => "Ferramentas do sistema",
        "mcp_tools" => "Ferramentas MCP",
        "custom_agents" => "Agentes",
        "memory_files" => "Arquivos de memória",
        "skills" => "Skills",
        "messages" => "Mensagens",
        _ => part.Name,
    };

    private static string Decimal(double value)
    {
        var rounded = Math.Round(value, 1);
        return rounded == Math.Floor(rounded)
            ? rounded.ToString("0", CultureInfo.InvariantCulture)
            : rounded.ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ',');
    }
}