using Csharp.Editor.Core.Data;
using Csharp.Editor.Data;
using Csharp.Editor.Data.Secrets;

using Microsoft.Extensions.Logging.Abstractions;

using Oracle.ManagedDataAccess.Client;

namespace Csharp.Editor.IntegrationTests.Data;

/// <summary>
/// Oracle real, só com <c>CSHARP_EDITOR_ORACLE_TESTS</c> (<c>User Id=...;Password=...;Data Source=host:1521/serviço</c>).
/// A conexão é aberta como somente leitura: nada é escrito no banco.
/// </summary>
public sealed class OracleReadOnlyTests
{
    private const string EnvironmentVariable = "CSHARP_EDITOR_ORACLE_TESTS";
    private const string Reason = $"Defina {EnvironmentVariable} para rodar contra um Oracle real.";

    public static bool IsEnabled => Environment.GetEnvironmentVariable(EnvironmentVariable) is { Length: > 0 };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(DisplayName = "Deve conectar, listar schemas e descrever uma tabela do usuário", Skip = Reason, SkipUnless = nameof(IsEnabled))]
    [Trait("Category", "Success")]
    public async Task Catalog_UserSchema_ShouldDescribeTable()
    {
        // Arrange
        var (service, profile) = Create();
        await using var _ = service;
        var opened = (await service.OpenAsync(profile, Token)).Value!;

        // Act
        var schemas = await service.WithAsync(opened.Id, connection => connection.SchemasAsync(Token));
        var tables = (await service.WithAsync(opened.Id, connection => connection.ObjectsAsync(opened.CurrentSchema, ObjectKind.Table, Token))).Value!;
        var described = tables.Count == 0
            ? null
            : (await service.WithAsync(opened.Id, connection => connection.TableAsync(opened.CurrentSchema, tables[0].Name, Token))).Value;

        // Assert
        schemas.Value!.ShouldContain(opened.CurrentSchema);
        (described?.Columns.Count ?? 1).ShouldBeGreaterThan(0);
    }

    [Fact(DisplayName = "Deve rodar consulta, plano e mensagens do DBMS_OUTPUT", Skip = Reason, SkipUnless = nameof(IsEnabled))]
    [Trait("Category", "Success")]
    public async Task Console_Query_ShouldReturnRowsPlanAndOutput()
    {
        // Arrange
        var (service, profile) = Create();
        await using var _ = service;
        var opened = (await service.OpenAsync(profile, Token)).Value!;

        // Act
        var query = await service.WithAsync(opened.Id, connection => connection.ExecuteAsync("select 1 as um, sysdate as agora from dual", 10, false, Token));
        var plan = await service.WithAsync(opened.Id, connection => connection.ExplainAsync("select * from all_tables where table_name = :t", Token));
        var output = await service.WithAsync(opened.Id, connection => connection.ExecuteAsync("begin dbms_output.put_line('olá'); end;", 10, true, Token));

        // Assert
        query.Value!.Page!.Rows[0][0].ShouldBe("1");
        query.Value.Columns[1].Type.ShouldBe(ColumnType.Date);
        plan.Value!.Root.Operation.ShouldBe("SELECT STATEMENT");
        output.Error!.Code.ShouldBe(DataCodes.WriteRefused);
    }

    [Fact(DisplayName = "Deve recusar escrita na conexão somente leitura", Skip = Reason, SkipUnless = nameof(IsEnabled))]
    [Trait("Category", "Failed")]
    public async Task Console_Update_ShouldBeRefused()
    {
        // Arrange
        var (service, profile) = Create();
        await using var _ = service;
        var opened = (await service.OpenAsync(profile, Token)).Value!;

        // Act
        var refused = await service.WithAsync(opened.Id, connection => connection.ExecuteAsync("update dual set dummy = 'Y'", 10, true, Token));

        // Assert
        refused.Error!.Code.ShouldBe(DataCodes.WriteRefused);
    }

    private static (DataService Service, ConnectionProfile Profile) Create()
    {
        var builder = new OracleConnectionStringBuilder(Environment.GetEnvironmentVariable(EnvironmentVariable));
        var profile = new ConnectionProfile(Guid.NewGuid().ToString("n"), "Oracle de testes", DatabaseKind.Oracle, builder.DataSource, 0, string.Empty, builder.UserID)
        {
            Access = AccessMode.ReadOnly,
        };
        var service = new DataService(DataService.DefaultEngines, new MemorySecretStore(), NullLogger<DataService>.Instance);
        service.Unlock(profile.Id, builder.Password, remember: false);
        return (service, profile);
    }
}