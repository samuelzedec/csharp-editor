using System.Text.Json;

using Csharp.Editor.Core.Data;

namespace Csharp.Editor.App.Features.Database;

/// <summary>
/// Uma connection string do <c>appsettings*.json</c> de um projeto. O texto completo, com a senha, fica só em
/// memória até a pessoa criar a conexão: a senha vai para o cofre e nunca para o perfil (ADR-0021).
/// </summary>
internal sealed record FoundConnection(string Name, string File, string Value, ParsedConnection Parsed)
{
    public string Title => Name;

    /// <summary>Banco, pasta do projeto e arquivo; o caminho inteiro fica na dica.</summary>
    public string Detail => $"{(Parsed.Kind == DatabaseKind.Oracle ? "Oracle" : "PostgreSQL")}, {Short(File)}";

    private static string Short(string file) =>
        Path.GetFileName(Path.GetDirectoryName(file)) is { Length: > 0 } project ? $"{project}/{Path.GetFileName(file)}" : file;

    public bool Matches(ConnectionProfile profile) =>
        profile.Kind == Parsed.Kind
        && string.Equals(profile.Host, Parsed.Host, StringComparison.OrdinalIgnoreCase)
        && (Parsed.Port <= 0 || profile.Port == Parsed.Port)
        && string.Equals(profile.Database, Parsed.Database, StringComparison.OrdinalIgnoreCase)
        && string.Equals(profile.Username, Parsed.Username, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Procura as connection strings que os projetos da solução usam, fora da UI thread.</summary>
internal static class SolutionConnections
{
    private const int MaxFiles = 200;

    private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", "node_modules", "packages", "TestResults" };

    public static Task<IReadOnlyList<FoundConnection>> FindAsync(string root, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<FoundConnection>>(() =>
        {
            List<FoundConnection> found = [];
            foreach (var file in Files(root).Take(MaxFiles))
            {
                cancellationToken.ThrowIfCancellationRequested();
                found.AddRange(Read(file, Path.GetRelativePath(root, file)));
            }

            return [.. found.DistinctBy(connection => (connection.Name, connection.Value))];
        }, cancellationToken);

    internal static IEnumerable<FoundConnection> Read(string path, string relative)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (IOException)
        {
            yield break;
        }
        catch (UnauthorizedAccessException)
        {
            yield break;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, Lenient);
        }
        catch (JsonException)
        {
            yield break;
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("ConnectionStrings", out var strings) || strings.ValueKind != JsonValueKind.Object)
                yield break;

            foreach (var entry in strings.EnumerateObject())
            {
                if (entry.Value.ValueKind != JsonValueKind.String || entry.Value.GetString() is not { Length: > 0 } value)
                    continue;

                var parsed = ConnectionStrings.Parse(value);
                if (parsed.IsSuccess && parsed.Value!.Host.Length > 0 && parsed.Value.Database.Length > 0)
                    yield return new FoundConnection(entry.Name, relative, value, parsed.Value);
            }
        }
    }

    private static IEnumerable<string> Files(string root)
    {
        var pending = new Stack<string>([root]);
        while (pending.TryPop(out var folder))
        {
            string[] files, folders;
            try
            {
                files = Directory.GetFiles(folder, "appsettings*.json");
                folders = Directory.GetDirectories(folder);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files.Order(StringComparer.Ordinal))
                yield return file;

            foreach (var child in folders.OrderDescending(StringComparer.Ordinal))
            {
                var name = Path.GetFileName(child);
                if (!name.StartsWith('.') && !SkippedFolders.Contains(name))
                    pending.Push(child);
            }
        }
    }
}