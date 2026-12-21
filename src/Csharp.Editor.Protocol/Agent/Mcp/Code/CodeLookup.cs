using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Language;
using Csharp.Editor.Core.Text;
using Csharp.Editor.Core.Workspace;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.Protocol.Roslyn;

namespace Csharp.Editor.Protocol.Agent.Mcp.Code;

/// <summary>
/// Traduz entre o que o agente sabe (arquivo, linha, nome) e o que o servidor pede (posição), e mostra o
/// resultado com caminho relativo e o texto da linha.
/// </summary>
internal sealed class CodeLookup(DocumentSyncFeature documents, ILanguageServerHost host)
{
    private const int MaxLocations = 100;
    private const int MaxCandidates = 5;
    private const int MaxLineLength = 200;
    private static readonly TimeSpan LoadPollInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>Argumentos das ferramentas que partem de um símbolo num arquivo.</summary>
    public const string SymbolSchema =
        """
        {
          "type": "object",
          "properties": {
            "file": { "type": "string", "description": "Caminho do arquivo .cs, relativo à solução ou absoluto." },
            "symbol": { "type": "string", "description": "Nome do símbolo como aparece no arquivo, sem parênteses. Ex.: AddLine." },
            "line": { "type": "integer", "description": "Linha (a partir de 1) onde o nome aparece. Se não for exata, vale a ocorrência mais próxima." }
          },
          "required": ["file", "symbol"]
        }
        """;

    /// <summary>Quanto a ferramenta espera a carga dos projetos (abertura da solução ou recarga depois de um restore).</summary>
    internal TimeSpan LoadLimit { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Espera a solução ficar pronta. Devolve o motivo para não consultar agora, ou nulo.</summary>
    public async Task<string?> WaitUntilReadyAsync(CancellationToken cancellationToken)
    {
        var start = Stopwatch.GetTimestamp();
        while (IsLoading && Stopwatch.GetElapsedTime(start) < LoadLimit)
            await Task.Delay(LoadPollInterval, cancellationToken).ConfigureAwait(false);

        if (host.Status == ServerStatus.Ready)
            return null;

        return IsLoading
            ? "A IDE ainda está carregando os projetos. Tente de novo em alguns segundos ou siga com as outras ferramentas."
            : "O servidor de linguagem da IDE não está rodando. Siga com as outras ferramentas.";
    }

    private bool IsLoading => host.Status is ServerStatus.Starting or ServerStatus.LoadingProjects;

    private string Root => host.Target?.RootDirectory ?? Environment.CurrentDirectory;

    public string FullPath(string path) => Path.GetFullPath(path, Root);

    public string Relative(string path)
    {
        var relative = Path.GetRelativePath(Root, path);
        return relative.StartsWith("..", StringComparison.Ordinal) ? path : relative;
    }

    public string Relative(DocumentUri uri) => uri.ToFilePath() is { IsSuccess: true } path ? Relative(path.Value) : uri.Value;

    /// <summary>
    /// Consulta o servidor nas ocorrências do nome, da mais próxima da linha pedida em diante, até uma
    /// delas ter resposta: a primeira pode estar num comentário ou numa string.
    /// </summary>
    public async Task<McpToolResult> QueryAsync<T>(
        JsonElement arguments,
        Func<DocumentUri, TextPosition, CancellationToken, Task<Result<T>>> query,
        Func<T, bool> hasAnswer,
        Func<T, string, Task<string>> format,
        CancellationToken cancellationToken)
    {
        if (await WaitUntilReadyAsync(cancellationToken).ConfigureAwait(false) is { } reason)
            return new McpToolResult(reason, IsError: true);

        if (arguments.String("file") is not { Length: > 0 } file || arguments.String("symbol") is not { Length: > 0 } symbol)
            return new McpToolResult("Informe \"file\" e \"symbol\".", IsError: true);

        var path = FullPath(file);
        if (await ReadAsync(path, cancellationToken).ConfigureAwait(false) is not { } content)
            return new McpToolResult($"Arquivo não encontrado: {file}", IsError: true);

        var text = new DocumentText(content);
        var positions = Occurrences(text, symbol, Line(arguments)).Take(MaxCandidates).ToList();
        if (positions.Count == 0)
            return new McpToolResult($"\"{symbol}\" não aparece em {Relative(path)}.", IsError: true);

        foreach (var position in positions)
        {
            var answer = await query(DocumentUri.FromFilePath(path), position, cancellationToken).ConfigureAwait(false);
            if (answer.IsFailure)
                return new McpToolResult(answer.Error.Message, IsError: true);

            if (answer.Value is { } value && hasAnswer(value))
                return new McpToolResult(await format(value, $"{symbol} em {Relative(path)}:{position.Line + 1}").ConfigureAwait(false));
        }

        return new McpToolResult($"Nenhum resultado para {symbol} em {Relative(path)}:{positions[0].Line + 1}.");
    }

    /// <summary>Uma linha por local: <c>src/Order.cs:12: texto da linha</c>.</summary>
    public async Task<string> DescribeAsync(IReadOnlyList<DefinitionLocation> locations, string title, CancellationToken cancellationToken)
    {
        var output = new StringBuilder(title);
        var texts = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var location in locations.Take(MaxLocations))
        {
            var line = location.Range.Start.Line;
            output.Append('\n').Append(Relative(location.Uri)).Append(':').Append(line + 1);
            if (location.IsMetadata)
                output.Append(" [de um pacote ou do .NET, código gerado dos metadados]");

            if (location.Uri.ToFilePath() is not { IsSuccess: true } path)
                continue;

            if (!texts.TryGetValue(path.Value, out var lines))
                texts[path.Value] = lines = (await ReadAsync(path.Value, cancellationToken).ConfigureAwait(false))?.ReplaceLineEndings("\n").Split('\n') ?? [];

            if (line < lines.Length)
                output.Append(": ").Append(Clip(lines[line].Trim()));
        }

        if (locations.Count > MaxLocations)
            output.Append(CultureInfo.InvariantCulture, $"\n… e mais {locations.Count - MaxLocations}.");

        return output.ToString();
    }

    private static string Clip(string text) => text.Length > MaxLineLength ? string.Concat(text.AsSpan(0, MaxLineLength), "…") : text;

    /// <summary>Texto como está no editor, se o arquivo estiver aberto; senão, o do disco.</summary>
    private async Task<string?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        var open = await documents.SnapshotAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        if (open.TryGetValue(DocumentUri.FromFilePath(path), out var document))
            return document.Text;

        try
        {
            return await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static int? Line(JsonElement arguments) =>
        arguments.Number("line") is { } number ? (int)number
        : int.TryParse(arguments.String("line"), NumberStyles.None, CultureInfo.InvariantCulture, out var text) ? text
        : null;

    /// <summary>Aceita também <c>Order.Place()</c> ou <c>List&lt;int&gt;</c>: vale o último nome, sem o resto.</summary>
    internal static IEnumerable<TextPosition> Occurrences(DocumentText text, string symbol, int? line)
    {
        var name = symbol.Split('(', '<')[0].Trim().Split('.')[^1];
        if (name.Length == 0)
            return [];

        var positions = Regex.Matches(text.Content, $@"(?<!\w){Regex.Escape(name)}(?!\w)", RegexOptions.CultureInvariant).Select(match => text.ToPosition(match.Index));
        return line is { } wanted ? positions.OrderBy(position => Math.Abs(position.Line + 1 - wanted)) : positions;
    }
}