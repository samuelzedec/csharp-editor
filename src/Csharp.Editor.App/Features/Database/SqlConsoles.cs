using System.Collections.Concurrent;

using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Data;
using Csharp.Editor.Core.Language;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.App.Features.Database;

/// <summary>
/// Consoles SQL: um arquivo <c>.sql</c> por conexão em <c>consoles/{perfil}/</c> no diretório de dados do usuário,
/// aberto no editor de texto. O perfil vem da pasta do arquivo, então qualquer <c>.sql</c> dali é console daquela
/// conexão. Também é a fonte de completar desses arquivos.
/// </summary>
internal sealed class SqlConsoles : IDocumentCompletion
{
    private readonly AppPaths _paths;
    private readonly DatabaseViewModel _database;
    private readonly ConcurrentDictionary<string, SqlCatalog> _catalogs = new(StringComparer.Ordinal);

    public SqlConsoles(AppPaths paths, DatabaseViewModel database, ResultsViewModel results)
    {
        (_paths, _database, Results) = (paths, database, results);
        database.ConnectionClosed += Forget;
    }

    public ResultsViewModel Results { get; }

    public DatabaseViewModel Database => _database;

    public string Root => Path.Combine(_paths.UserDataDirectory, "consoles");

    /// <summary>O perfil do console, pela pasta do arquivo; nulo para qualquer outro arquivo.</summary>
    public ConnectionProfile? ProfileOf(EditorDocumentViewModel document)
    {
        var folder = Path.GetDirectoryName(document.FilePath);
        if (document.Extension != ".sql" || folder is null || !Same(Path.GetDirectoryName(folder), Root))
            return null;

        var id = Path.GetFileName(folder);
        return _database.Profiles.FirstOrDefault(profile => FolderName(profile.Id) == id);
    }

    /// <summary>O arquivo do console da conexão, criado com uma linha de ajuda na primeira vez.</summary>
    public async Task<string> EnsureFileAsync(ConnectionProfile profile, CancellationToken cancellationToken)
    {
        var folder = Path.Combine(Root, FolderName(profile.Id));
        if (Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*.sql").Order(StringComparer.Ordinal).FirstOrDefault() is { } existing)
            return existing;

        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, FileName(profile.Name) + ".sql");
        var help = $"-- Console de {profile.Name}. ⌘/Ctrl+Enter executa a instrução do cursor (ou a seleção), "
            + $"⌘/Ctrl+Shift+Enter executa o script e ⌘/Ctrl+E mostra o plano.{Environment.NewLine}{Environment.NewLine}";
        await File.WriteAllTextAsync(path, help, cancellationToken);
        return path;
    }

    /// <summary>
    /// As instruções a executar: as da seleção; sem seleção, a do cursor ou, em <paramref name="script"/>, todas.
    /// Lê o texto fora da UI thread.
    /// </summary>
    /// <summary>O SQL da string do C# sob o cursor; o texto é lido aqui e analisado fora da UI thread.</summary>
    public static Task<CodeString?> CodeSqlAsync(EditorDocumentViewModel document)
    {
        var text = document.Document.Text;
        var caret = Offset(document, document.Caret);
        return Task.Run(() => CodeSql.At(text, caret) is { } found && CodeSql.IsSql(found.Text) ? found : null);
    }

    public static Task<IReadOnlyList<string>> StatementsAsync(EditorDocumentViewModel document, DatabaseKind kind, bool script)
    {
        var text = document.Document.Text;
        var selection = document.Selection is { IsEmpty: false } range ? (Offset(document, range.Start), Offset(document, range.End)) : ((int, int)?)null;
        var caret = Offset(document, document.Caret);
        return Task.Run<IReadOnlyList<string>>(() =>
        {
            if (selection is var (start, end))
                return [.. SqlScript.Split(text[Math.Min(start, end)..Math.Max(start, end)], kind).Select(statement => statement.Text)];

            if (script)
                return [.. SqlScript.Split(text, kind).Select(statement => statement.Text)];

            return SqlScript.At(text, caret, kind) is { } at ? [at.Text] : [];
        });
    }

    /// <summary>Executa no painel de resultados. Escrita bem-sucedida pode ter mudado o catálogo, que é lido de novo.</summary>
    public async Task RunAsync(OpenConnection connection, IReadOnlyList<string> statements, CancellationToken cancellationToken)
    {
        await Results.RunAsync(connection, statements, cancellationToken);
        if (statements.Any(statement => SqlScript.Classify(statement, connection.Profile.Kind) == StatementKind.Write))
            Catalog(connection).Clear();
    }

    public bool Handles(EditorDocumentViewModel document) => ProfileOf(document) is not null;

    /// <summary>Completa só com a conexão já aberta: completar não pede senha nem conecta.</summary>
    public async Task<CompletionList> CompleteAsync(EditorDocumentViewModel document, int offset, bool explicitRequest, CancellationToken cancellationToken)
    {
        if (ProfileOf(document) is not { } profile || _database.ConnectionOf(profile.Id) is not { } connection)
            return CompletionList.Empty;

        var text = document.Document.Text;
        var catalog = Catalog(connection);
        return await Task.Run(() => SqlCompletion.CompleteAsync(text, offset, explicitRequest, catalog, cancellationToken), cancellationToken);
    }

    public void Forget(OpenConnection connection)
    {
        _catalogs.TryRemove(connection.ConnectionId, out _);
        Results.Forget(connection);
    }

    private SqlCatalog Catalog(OpenConnection connection) =>
        _catalogs.GetOrAdd(connection.ConnectionId, _ => new SqlCatalog(_database.Client, connection));

    internal static int Offset(EditorDocumentViewModel document, TextPosition position)
    {
        var line = Math.Clamp(position.Line + 1, 1, document.Document.LineCount);
        var text = document.Document.GetLineByNumber(line);
        return text.Offset + Math.Clamp(position.Character, 0, text.Length);
    }

    private static bool Same(string? a, string b) =>
        a is not null && string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar), StringComparison.Ordinal);

    private static string FolderName(string id) => FileName(id);

    private static string FileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string([.. name.Select(c => invalid.Contains(c) || c is '/' or '\\' or ':' ? '_' : c)]).Trim().Trim('.');
        return clean.Length == 0 ? "console" : clean;
    }
}