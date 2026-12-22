using System.Text.Json;

using Csharp.Editor.Protocol.Lsp.Language;

namespace Csharp.Editor.Protocol.Agent.Mcp.Code;

internal sealed class SymbolsTool(LanguageFeatures language, CodeLookup lookup) : IMcpTool
{
    private const int MaxSymbols = 60;

    public string Name => "symbols";

    public string Description => "Procura tipos e membros C# da solução pelo nome, inteiro ou em parte. Use para achar em que arquivo algo está.";

    public string InputSchema =>
        """
        {
          "type": "object",
          "properties": {
            "query": { "type": "string", "description": "Nome ou parte dele. Ex.: Order, AddLine." }
          },
          "required": ["query"]
        }
        """;

    public bool IsReadOnly => true;

    public async Task<McpToolResult> CallAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        if (await lookup.WaitUntilReadyAsync(cancellationToken).ConfigureAwait(false) is { } reason)
            return new McpToolResult(reason, IsError: true);

        if (arguments.String("query") is not { Length: > 0 } query)
            return new McpToolResult("Informe \"query\".", IsError: true);

        var found = await language.SymbolsAsync(query, cancellationToken).ConfigureAwait(false);
        if (found.IsFailure)
            return new McpToolResult(found.Error.Message, IsError: true);

        if (found.Value.Count == 0)
            return new McpToolResult($"Nenhum símbolo com \"{query}\".");

        var lines = found.Value.Take(MaxSymbols).Select(symbol =>
            $"{symbol.Kind} {symbol.Name}{(string.IsNullOrEmpty(symbol.Container) ? string.Empty : $" ({symbol.Container})")} — {lookup.Relative(symbol.Location.Uri)}:{symbol.Location.Range.Start.Line + 1}");
        var rest = found.Value.Count > MaxSymbols ? $"\n… e mais {found.Value.Count - MaxSymbols}. Refine a busca." : string.Empty;
        return new McpToolResult(string.Join('\n', lines) + rest);
    }
}