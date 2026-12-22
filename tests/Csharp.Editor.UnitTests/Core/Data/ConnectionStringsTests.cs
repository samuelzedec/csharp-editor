using Csharp.Editor.Core.Data;

namespace Csharp.Editor.UnitTests.Core.Data;

public sealed class ConnectionStringsTests
{
    private readonly Faker _faker = new();

    [Fact(DisplayName = "Deve ler a connection string do Npgsql e separar a senha das opções")]
    [Trait("Category", "Success")]
    public void Parse_NpgsqlKeyValues_ShouldFillFieldsAndKeepPasswordApart()
    {
        // Arrange
        var host = _faker.Internet.DomainName();
        var password = _faker.Internet.Password();

        // Act
        var result = ConnectionStrings.Parse($"Host={host};Port=6543;Database=vendas;Username=app;Password={password};SSL Mode=Require;Search Path=loja,public");

        // Assert
        var parsed = result.Value.ShouldNotBeNull();
        parsed.ShouldBe(new ParsedConnection(DatabaseKind.PostgreSql, host, 6543, "vendas", "app")
        {
            Password = password,
            DefaultSchema = "loja",
            Options = "SSL Mode=Require",
        });
    }

    [Fact(DisplayName = "Deve ler a URL postgres:// com usuário, senha, porta e sslmode")]
    [Trait("Category", "Success")]
    public void Parse_PostgresUrl_ShouldFillFields()
    {
        // Arrange
        var text = "postgresql://ana:s%40nha@db.local:5544/estoque?sslmode=require";

        // Act
        var parsed = ConnectionStrings.Parse(text).Value.ShouldNotBeNull();

        // Assert
        parsed.ShouldBe(new ParsedConnection(DatabaseKind.PostgreSql, "db.local", 5544, "estoque", "ana") { Password = "s@nha", Options = "SSL Mode=Require" });
    }

    [Fact(DisplayName = "Deve ler User Id e Data Source do Oracle em EZConnect")]
    [Trait("Category", "Success")]
    public void Parse_OracleEasyConnect_ShouldFillFields()
    {
        // Arrange
        var text = "User Id=HR;Password=segredo;Data Source=ora.local:1522/ORCLPDB1";

        // Act
        var parsed = ConnectionStrings.Parse(text).Value.ShouldNotBeNull();

        // Assert
        parsed.ShouldBe(new ParsedConnection(DatabaseKind.Oracle, "ora.local", 1522, "ORCLPDB1", "HR") { Password = "segredo" });
    }

    [Fact(DisplayName = "Deve manter o descritor do Oracle inteiro no host e tirar o serviço dele")]
    [Trait("Category", "Success")]
    public void Parse_OracleDescriptor_ShouldKeepDescriptorAsHost()
    {
        // Arrange
        var descriptor = "(DESCRIPTION=(ADDRESS=(PROTOCOL=TCP)(HOST=ora)(PORT=1521))(CONNECT_DATA=(SERVICE_NAME=VENDAS)))";

        // Act
        var parsed = ConnectionStrings.Parse($"User Id=app;Data Source={descriptor}").Value.ShouldNotBeNull();

        // Assert
        parsed.ShouldBe(new ParsedConnection(DatabaseKind.Oracle, descriptor, 0, "VENDAS", "app"));
    }

    [Fact(DisplayName = "Deve ler a URL JDBC thin do Oracle com SID como descritor")]
    [Trait("Category", "Success")]
    public void Parse_OracleJdbcWithSid_ShouldBuildDescriptor()
    {
        // Act
        var parsed = ConnectionStrings.Parse("jdbc:oracle:thin:scott/tiger@ora.local:1521:ORCL").Value.ShouldNotBeNull();

        // Assert
        parsed.Kind.ShouldBe(DatabaseKind.Oracle);
        parsed.Host.ShouldBe("(DESCRIPTION=(ADDRESS=(PROTOCOL=TCP)(HOST=ora.local)(PORT=1521))(CONNECT_DATA=(SID=ORCL)))");
        parsed.Database.ShouldBe("ORCL");
        parsed.Username.ShouldBe("scott");
        parsed.Password.ShouldBe("tiger");
    }

    [Fact(DisplayName = "Deve tratar host:porta/serviço sem chaves como EZConnect do Oracle com porta padrão")]
    [Trait("Category", "Success")]
    public void Parse_BareEasyConnectWithoutPort_ShouldUseDefaultPort()
    {
        // Act
        var parsed = ConnectionStrings.Parse("ora.local/XEPDB1").Value.ShouldNotBeNull();

        // Assert
        parsed.ShouldBe(new ParsedConnection(DatabaseKind.Oracle, "ora.local", 1521, "XEPDB1", string.Empty));
    }

    [Fact(DisplayName = "Deve aceitar valores entre aspas com ponto e vírgula dentro")]
    [Trait("Category", "Success")]
    public void Parse_QuotedValue_ShouldKeepSemicolon()
    {
        // Act
        var parsed = ConnectionStrings.Parse("Host=localhost;Database=app;Username=ana;Password=\"a;b\"\"c\"").Value.ShouldNotBeNull();

        // Assert
        parsed.Password.ShouldBe("a;b\"c");
    }

    [Theory(DisplayName = "Deve recusar texto que não é connection string")]
    [Trait("Category", "Failed")]
    [InlineData("")]
    [InlineData("isto não é uma conexão")]
    [InlineData("Username=ana;Database=app")]
    [InlineData("jdbc:sqlserver://host;databaseName=x")]
    public void Parse_UnknownFormat_ShouldFail(string text)
    {
        // Act
        var result = ConnectionStrings.Parse(text);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(DataCodes.InvalidRequest);
    }
}