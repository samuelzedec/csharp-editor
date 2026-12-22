namespace Csharp.Editor.Core.Data;

/// <summary>Bancos que o servidor de dados sabe abrir (ADR-0021).</summary>
public enum DatabaseKind
{
    Oracle,
    PostgreSql,
}

/// <summary>O que a conexão deixa fazer com os dados.</summary>
public enum AccessMode
{
    /// <summary>Lê e escreve sem perguntar.</summary>
    Free,

    /// <summary>Cada instrução que escreve pede confirmação antes de rodar.</summary>
    ConfirmWrites,

    /// <summary>Recusa toda instrução que escreve; a transação do console é somente leitura.</summary>
    ReadOnly,
}

/// <summary>O que o Claude pode ver desta conexão (ADR-0024).</summary>
public enum ClaudeAccess
{
    None,
    Structure,
    StructureAndData,
}

/// <summary>Cor da conexão, para distinguir de relance produção de teste.</summary>
public enum ConnectionColor
{
    None,
    Green,
    Yellow,
    Red,
    Blue,
}

/// <summary>
/// Uma conexão salva. Nunca guarda senha: ela fica no cofre do sistema, pelo <see cref="Id"/> (ADR-0023).
/// </summary>
/// <param name="Database">Nome do serviço no Oracle; nome do banco no PostgreSQL.</param>
public sealed record ConnectionProfile(string Id, string Name, DatabaseKind Kind, string Host, int Port, string Database, string Username)
{
    /// <summary>Schema aberto por padrão; nulo usa o do usuário.</summary>
    public string? DefaultSchema { get; init; }

    public AccessMode Access { get; init; } = AccessMode.Free;

    public ClaudeAccess Claude { get; init; } = ClaudeAccess.Structure;

    public ConnectionColor Color { get; init; } = ConnectionColor.None;

    /// <summary>Opções extras do driver, no formato da connection string (<c>SSL Mode=Require</c>), sem senha.</summary>
    public string? Options { get; init; }

    public static int DefaultPort(DatabaseKind kind) => kind switch
    {
        DatabaseKind.Oracle => 1521,
        DatabaseKind.PostgreSql => 5432,
        _ => 0,
    };
}