using Csharp.Editor.Core.Data;

namespace Csharp.Editor.App.Features.Database;

internal sealed record PasswordAnswer(string Password, bool Remember);

/// <summary>O que fazer com a transação aberta antes de fechar o console, desconectar ou sair.</summary>
internal enum TransactionChoice
{
    Commit,
    Rollback,
    Cancel,
}

/// <summary>Diálogos do banco, atrás de uma interface para os testes do painel.</summary>
internal interface IDatabaseDialogs
{
    /// <summary>Pede a senha da conexão; nulo quando o usuário cancela.</summary>
    Task<PasswordAnswer?> AskPasswordAsync(ConnectionProfile profile, string? problem);

    /// <summary>Mostra o diálogo de conexão; verdadeiro quando o usuário salvou.</summary>
    Task<bool> EditConnectionAsync(ConnectionEditorViewModel editor);

    /// <summary>Há escrita não confirmada na conexão: confirmar, desfazer ou cancelar o que ia fazer.</summary>
    Task<TransactionChoice> AskPendingTransactionAsync(string connectionName, string action);

    /// <summary>Conexão marcada para confirmar escritas: mostra a instrução e pergunta se roda.</summary>
    Task<bool> ConfirmWriteAsync(string connectionName, string sql);

    /// <summary>Em qual conexão usar o SQL do código; nulo quando o usuário cancela.</summary>
    Task<ConnectionProfile?> ChooseConnectionAsync(IReadOnlyList<ConnectionProfile> profiles, string action);
}