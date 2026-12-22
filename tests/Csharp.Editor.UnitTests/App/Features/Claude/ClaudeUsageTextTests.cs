using Csharp.Editor.App.Features.Claude;
using Csharp.Editor.Core.Agent;

namespace Csharp.Editor.UnitTests.App.Features.Claude;

public sealed class ClaudeUsageTextTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);

    [Theory(DisplayName = "Deve abreviar a contagem de tokens em pt-br")]
    [Trait("Category", "Success")]
    [InlineData(0, "0")]
    [InlineData(412, "412")]
    [InlineData(999, "999")]
    [InlineData(1_000, "1 mil")]
    [InlineData(9_626, "9,6 mil")]
    [InlineData(28_000, "28 mil")]
    [InlineData(152_300, "152 mil")]
    [InlineData(1_000_000, "1 mi")]
    [InlineData(1_240_000, "1,2 mi")]
    public void Tokens_ShouldAbbreviate(long tokens, string expected) => ClaudeUsageText.Tokens(tokens).ShouldBe(expected);

    [Theory(DisplayName = "Deve mostrar o percentual inteiro, sem arredondar um uso pequeno para zero")]
    [Trait("Category", "Success")]
    [InlineData(0, "0%")]
    [InlineData(0.004, "<1%")]
    [InlineData(0.38, "38%")]
    [InlineData(0.995, "100%")]
    public void Percent_ShouldRound(double fraction, string expected) => ClaudeUsageText.Percent(fraction).ShouldBe(expected);

    [Theory(DisplayName = "Deve dizer quando o limite renova, pelo dia relativo a hoje")]
    [Trait("Category", "Success")]
    [InlineData(3, "renova às 13:00")]
    [InlineData(24, "renova amanhã às 10:00")]
    [InlineData(96, "renova sáb. às 10:00")]
    [InlineData(240, "renova em 01/01 às 10:00")]
    public void Reset_ShouldDescribeDay(int hoursAhead, string expected) =>
        ClaudeUsageText.Reset(Now.AddHours(hoursAhead), TimeZoneInfo.Utc, Now).ShouldBe(expected);

    [Theory(DisplayName = "Deve traduzir as partes conhecidas da janela e manter o nome das outras")]
    [Trait("Category", "Success")]
    [InlineData("messages", "Messages", "Mensagens")]
    [InlineData("system_tools", "System tools", "Ferramentas do sistema")]
    [InlineData("plugin_x", "Plugin X", "Plugin X")]
    public void PartName_ShouldTranslateKnownIds(string id, string name, string expected) =>
        ClaudeUsageText.PartName(new AgentContextPart(id, name, 1)).ShouldBe(expected);
}