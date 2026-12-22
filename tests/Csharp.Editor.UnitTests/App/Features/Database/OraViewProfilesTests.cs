using System.Text.Json;

using Csharp.Editor.App.Features.Database;
using Csharp.Editor.Core.Data;

namespace Csharp.Editor.UnitTests.App.Features.Database;

public sealed class OraViewProfilesTests
{
    private static IReadOnlyList<ConnectionProfile> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return OraViewProfiles.Parse(document.RootElement);
    }

    [Fact(DisplayName = "Deve converter o perfil do OraView por serviço, com cor e schema")]
    [Trait("Category", "Success")]
    public void Parse_ServiceNameProfile_ShouldMapFields()
    {
        // Act
        var profiles = Parse("""
            {"version":1,"profiles":[{"id":"42","name":"Homologação","endpoint":{"type":"address","host":"ora.local","port":1522,"serviceKind":"serviceName","service":"HML"},"username":"app","defaultSchema":"VENDAS","color":"yellow","accessMode":"readWrite"}]}
            """);

        // Assert
        profiles.ShouldHaveSingleItem().ShouldBe(new ConnectionProfile("oraview-42", "Homologação", DatabaseKind.Oracle, "ora.local", 1522, "HML", "app")
        {
            DefaultSchema = "VENDAS",
            Color = ConnectionColor.Yellow,
        });
    }

    [Theory(DisplayName = "Deve trazer a política do OraView: vermelho pede confirmação e somente leitura continua")]
    [Trait("Category", "Success")]
    [InlineData("red", "readWrite", AccessMode.ConfirmWrites)]
    [InlineData("red", "readOnly", AccessMode.ReadOnly)]
    [InlineData("green", "readWrite", AccessMode.Free)]
    public void Parse_ColorAndAccess_ShouldMapPolicy(string color, string access, AccessMode expected)
    {
        // Act
        var profiles = Parse($$"""
            {"profiles":[{"id":"1","name":"x","endpoint":{"type":"address","host":"h","port":1521,"serviceKind":"serviceName","service":"S"},"username":"u","color":"{{color}}","accessMode":"{{access}}"}]}
            """);

        // Assert
        profiles.ShouldHaveSingleItem().Access.ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve montar o descritor quando o perfil do OraView usar SID")]
    [Trait("Category", "Success")]
    public void Parse_SidProfile_ShouldBuildDescriptor()
    {
        // Act
        var profiles = Parse("""
            {"profiles":[{"id":"1","name":"Legado","endpoint":{"type":"address","host":"velho","port":1521,"serviceKind":"sid","service":"ORCL"},"username":"u","color":"none","accessMode":"readWrite"}]}
            """);

        // Assert
        var profile = profiles.ShouldHaveSingleItem();
        profile.Host.ShouldBe("(DESCRIPTION=(ADDRESS=(PROTOCOL=TCP)(HOST=velho)(PORT=1521))(CONNECT_DATA=(SID=ORCL)))");
        profile.Port.ShouldBe(0);
    }

    [Fact(DisplayName = "Deve pular perfis incompletos e manter os bons")]
    [Trait("Category", "Failed")]
    public void Parse_BrokenProfile_ShouldSkipIt()
    {
        // Act
        var profiles = Parse("""
            {"profiles":[
              {"id":"1","name":"Sem endpoint","username":"u"},
              {"id":"2","name":"Descritor","endpoint":{"type":"descriptor","descriptor":"(DESCRIPTION=...)"},"username":"u"}
            ]}
            """);

        // Assert
        profiles.ShouldHaveSingleItem().Name.ShouldBe("Descritor");
    }

    [Fact(DisplayName = "Deve devolver lista vazia quando o arquivo não tiver perfis")]
    [Trait("Category", "Failed")]
    public void Parse_NoProfiles_ShouldReturnEmpty()
    {
        // Act
        var profiles = Parse("""{"version":1}""");

        // Assert
        profiles.ShouldBeEmpty();
    }
}