using Csharp.Editor.App.Features.Claude;
using Csharp.Editor.Core.Agent;

namespace Csharp.Editor.UnitTests.App.Features.Claude;

public sealed class ClaudeAccountOptionTests
{
    [Theory(DisplayName = "Deve mostrar o plano com o nome comercial")]
    [Trait("Category", "Success")]
    [InlineData("pro", "Pro")]
    [InlineData("team", "Team")]
    [InlineData("MAX", "Max")]
    [InlineData("novo_plano", "Novo_plano")]
    [InlineData(null, "Assinatura")]
    public void PlanName_KnownAndUnknown_ShouldFormat(string? plan, string expected)
    {
        // Act
        var name = ClaudeAccountOption.PlanName(plan);

        // Assert
        name.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve chamar de Pessoal a conta sem organização e mostrar o comando com o e-mail")]
    [Trait("Category", "Success")]
    public void Option_PersonalAccount_ShouldDescribe()
    {
        // Act
        var option = new ClaudeAccountOption(FakeAgentAccounts.Personal);

        // Assert
        option.Title.ShouldBe("Pessoal");
        option.Plan.ShouldBe("Pro");
        option.Detail.ShouldBe("claude, pessoa@exemplo.com");
    }

    [Fact(DisplayName = "Deve avisar que a conta não está conectada no lugar do plano")]
    [Trait("Category", "Failed")]
    public void Option_LoggedOut_ShouldSayNotConnected()
    {
        // Act
        var option = new ClaudeAccountOption(new AgentAccount("/bin/claude-x", IsLoggedIn: false, null, null, null));

        // Assert
        option.Plan.ShouldBe("Não conectada");
        option.Detail.ShouldBe("claude-x");
    }
}