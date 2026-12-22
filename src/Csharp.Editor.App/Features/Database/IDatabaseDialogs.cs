using Csharp.Editor.Core.Data;

namespace Csharp.Editor.App.Features.Database;

internal sealed record PasswordAnswer(string Password, bool Remember);

/// <summary>Diálogos do banco, atrás de uma interface para os testes do painel.</summary>
internal interface IDatabaseDialogs
{
    /// <summary>Pede a senha da conexão; nulo quando o usuário cancela.</summary>
    Task<PasswordAnswer?> AskPasswordAsync(ConnectionProfile profile, string? problem);

    /// <summary>Mostra o diálogo de conexão; verdadeiro quando o usuário salvou.</summary>
    Task<bool> EditConnectionAsync(ConnectionEditorViewModel editor);
}