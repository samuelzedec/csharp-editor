using Csharp.Editor.Protocol.Agent;

namespace Csharp.Editor.UnitTests.Protocol.Agent;

public sealed class ClaudeAccountsTests
{
    [Fact(DisplayName = "Deve listar o claude primeiro, depois os scripts por nome e por fim os escolhidos, sem repetir")]
    [Trait("Category", "Success")]
    public void Candidates_ScriptsAndExtras_ShouldOrderWithoutDuplicates()
    {
        // Arrange
        Dictionary<string, string[]> scripts = new()
        {
            ["/home/ana/.local/bin"] = ["/home/ana/.local/bin/claude-zeta", "/home/ana/.local/bin/claude-alfa"],
            ["/usr/local/bin"] = ["/usr/local/bin/claude-alfa"],
        };

        // Act
        var candidates = ClaudeAccounts.Candidates(
            "/home/ana/.local/bin/claude",
            ["/usr/local/bin", "/home/ana/.local/bin"],
            ["/opt/claude-cliente", "/home/ana/.local/bin/claude-zeta"],
            directory => scripts.GetValueOrDefault(directory, []));

        // Assert
        candidates.ShouldBe(["/home/ana/.local/bin/claude", "/home/ana/.local/bin/claude-alfa", "/home/ana/.local/bin/claude-zeta", "/opt/claude-cliente"]);
    }

    [Fact(DisplayName = "Deve usar só os comandos escolhidos quando o claude não está instalado")]
    [Trait("Category", "Success")]
    public void Candidates_WithoutClaude_ShouldKeepExtras()
    {
        // Act
        var candidates = ClaudeAccounts.Candidates(null, [], ["/opt/claude-cliente"], _ => []);

        // Assert
        candidates.ShouldBe(["/opt/claude-cliente"]);
    }

    [Fact(DisplayName = "Deve ler a organização, o plano e o e-mail de uma conta de empresa")]
    [Trait("Category", "Success")]
    public void Parse_TeamAccount_ShouldReadOrganization()
    {
        // Arrange
        const string status = """{"loggedIn":true,"email":"ana@empresa.com","orgName":"Empresa SA","subscriptionType":"team"}""";

        // Act
        var account = ClaudeAccounts.Parse("/bin/claude-empresa", status);

        // Assert
        account.ShouldNotBeNull();
        account.IsLoggedIn.ShouldBeTrue();
        account.Organization.ShouldBe("Empresa SA");
        account.Plan.ShouldBe("team");
        account.Email.ShouldBe("ana@empresa.com");
        account.CommandName.ShouldBe("claude-empresa");
    }

    [Fact(DisplayName = "Deve tratar como pessoal a organização que o Claude cria com o e-mail")]
    [Trait("Category", "Success")]
    public void Parse_PersonalOrganization_ShouldHaveNoOrganization()
    {
        // Arrange
        const string status = """{"loggedIn":true,"email":"ana@exemplo.com","orgName":"ana@exemplo.com's Organization","subscriptionType":"pro"}""";

        // Act
        var account = ClaudeAccounts.Parse("/bin/claude", status);

        // Assert
        account.ShouldNotBeNull();
        account.Organization.ShouldBeNull();
        account.Plan.ShouldBe("pro");
    }

    [Fact(DisplayName = "Deve aceitar a conta desconectada, que o painel mostra para o usuário entrar")]
    [Trait("Category", "Success")]
    public void Parse_LoggedOut_ShouldKeepAccount()
    {
        // Act
        var account = ClaudeAccounts.Parse("/bin/claude", """{"loggedIn":false}""");

        // Assert
        account.ShouldNotBeNull();
        account.IsLoggedIn.ShouldBeFalse();
    }

    [Theory(DisplayName = "Deve descartar a saída que não é o status de uma conta")]
    [Trait("Category", "Failed")]
    [InlineData("")]
    [InlineData("Usage: claude [options]")]
    [InlineData("""{"version":"2.1"}""")]
    [InlineData("""{"loggedIn":"sim"}""")]
    [InlineData("[]")]
    public void Parse_NotAccountStatus_ShouldReturnNull(string output)
    {
        // Act
        var account = ClaudeAccounts.Parse("/bin/claude-outro", output);

        // Assert
        account.ShouldBeNull();
    }
}